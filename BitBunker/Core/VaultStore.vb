Option Strict On
Option Explicit On

Imports System.Buffers.Binary
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading

''' <summary>The vault's file list was damaged, or the vault cannot be used as it is.</summary>
Public Class VaultException
    Inherits IOException
    Public Sub New(message As String, Optional inner As Exception = Nothing)
        MyBase.New(message, inner)
    End Sub
End Class

''' <summary>A file or folder inside a vault.</summary>
Public NotInheritable Class VaultNode
    Friend Sub New()
    End Sub
    Public Property Id As Guid
    Public Property Parent As VaultNode
    Public Property Name As String = ""
    Public Property IsFolder As Boolean
    Public Property Attributes As UInteger
    Public Property Created As Long          ' FILETIME (UTC)
    Public Property Accessed As Long
    Public Property Modified As Long
    Public Property Size As Long
    ''' <summary>Bytes that were really written. From here up to Size the file reads as zeros.</summary>
    Friend Property Valid As Long
    Public ReadOnly Property Children As SortedDictionary(Of String, VaultNode)
        Get
            Return _children
        End Get
    End Property
    Friend _children As SortedDictionary(Of String, VaultNode)
    Friend Handles_ As Integer
    Friend Deleted As Boolean
    Friend MetaDirty As Boolean
    ' only while the file is open
    Friend Data As FileStream
    Friend Aes As AesGcm
    Friend Chunk As Byte()
    Friend ChunkIndex As Long = -1
    Friend ChunkDirty As Boolean
    Friend DataUnsynced As Boolean

    Public ReadOnly Property FullPath As String
        Get
            If Parent Is Nothing Then Return "\"
            Dim up = Parent.FullPath
            Return If(up = "\", "\", up & "\") & Name
        End Get
    End Property
End Class

''' <summary>
''' A vault is a normal folder that holds only encrypted files:
'''   vault.key        two random 256-bit main keys, each locked with its own password (vault.key.bak = a copy)
'''   index.N, index2.N  one list for each main key: names, sizes and dates: a snapshot followed by a journal of changes, all AES-256-GCM
'''   data\ab\abcd...  the contents, one file each, in 32 KB pieces: length (4) | nonce (12) | tag (16) | data
''' One main key is for the user's files. The other is for the optional second password, or random and thrown away; the
''' two look the same from outside, so there is never a mark that says which is which.
''' Every file has its own key (HKDF from the main key and the file's id). Changes to the file list go to the journal
''' at once, so a crash or a power cut leaves the last complete state. Thread-safe.
''' </summary>
Public NotInheritable Class VaultStore
    Inherits FileStore

    Public Const KeyFile As String = "vault.key"
    Friend Const PieceSize As Integer = 32 * 1024
    Private Const PieceHeader As Integer = 32
    Private Const Stride As Integer = PieceSize + PieceHeader
    Private Const IndexHeaderSize As Integer = 12
    Private Const MaxRecord As Integer = 16 * 1024 * 1024
    Private Const FileAttributeDirectory As UInteger = &H10UI
    Private Const FileAttributeArchive As UInteger = &H20UI
    Private Shared ReadOnly KeyMagic As Byte() = Encoding.ASCII.GetBytes("KVKY")
    Private Shared ReadOnly IndexMagic As Byte() = Encoding.ASCII.GetBytes("KVIX")

    Private ReadOnly _lock As New Object()
    Private ReadOnly _folder As String
    Private ReadOnly _master As Byte()
    Private ReadOnly _area As Integer
    Private ReadOnly _indexAes As AesGcm
    Private ReadOnly _nodes As New Dictionary(Of Guid, VaultNode)
    Private ReadOnly _open As New HashSet(Of VaultNode)
    Private ReadOnly _lockFile As FileStream
    Private _index As FileStream
    Private _generation As Long
    Private _sequence As Long
    Private _snapshotEnd As Long
    Private _indexUnsynced As Boolean
    ''' <summary>Closed files whose contents may still be only in Windows' memory.</summary>
    Private ReadOnly _unsynced As New HashSet(Of Guid)
    Private _disposed As Boolean

    Public Overrides ReadOnly Property Folder As String
        Get
            Return _folder
        End Get
    End Property

    ''' <summary>Files (not folders) some program has open right now.</summary>
    Public Overrides ReadOnly Property OpenFiles As Integer
        Get
            SyncLock _lock
                Return _open.Where(Function(n) Not n.IsFolder).Count()
            End SyncLock
        End Get
    End Property

    ' ---------- making and opening ----------

    Public Shared Function IsVault(folder As String) As Boolean
        Return folder <> "" AndAlso (File.Exists(Path.Combine(folder, KeyFile)) OrElse File.Exists(Path.Combine(folder, KeyFile & ".bak")))
    End Function

    ''' <summary>Makes an empty vault in a new or empty folder.</summary>
    Public Shared Sub Create(folder As String, password As String)
        If String.IsNullOrEmpty(password) Then Throw New ArgumentException(Tr("Type a password."))
        folder = Path.GetFullPath(folder)
        If File.Exists(folder) OrElse (Directory.Exists(folder) AndAlso Directory.EnumerateFileSystemEntries(folder).Any()) Then
            Throw New IOException(Tr("Choose a new or an empty folder: {0}", folder))
        End If
        Directory.CreateDirectory(folder)
        Using k As New Unlocked With {.Master = RandomNumberGenerator.GetBytes(32), .Area = RandomNumberGenerator.GetInt32(2)}
            MakeEmptyList(folder, k.Master, k.Area)
            MakeEmptyList(folder, RandomNumberGenerator.GetBytes(32), 1 - k.Area)
            k.OtherSlot = RandomNumberGenerator.GetBytes(SlotSize)
            WriteKeyFiles(folder, k, password)
        End Using
        File.WriteAllText(Path.Combine(folder, "README.txt"),
            "This folder is an encrypted BitBunker vault. Do not rename, move or delete the files in it by hand." & Environment.NewLine &
            "Αυτός ο φάκελος είναι κρυπτογραφημένη κρύπτη του BitBunker. Μην αλλάζετε τα αρχεία του με το χέρι." & Environment.NewLine)
    End Sub

    Private Shared Sub MakeEmptyList(folder As String, master As Byte(), area As Integer)
        For Each old In Directory.GetFiles(folder, IndexName(area) & "*")
            File.Delete(old)
        Next
        Using store As New VaultStore(folder, master, area, isNew:=True)
        End Using
    End Sub

    Public Shared Function Open(folder As String, password As String, Optional readOnly_ As Boolean = False) As VaultStore
        folder = Path.GetFullPath(folder)
        Using k = ReadKey(folder, password)
            Return New VaultStore(folder, k.Master, k.Area, isNew:=False) With {.IsReadOnly = readOnly_}.CheckDamage()
        End Using
    End Function

    Private Function CheckDamage() As VaultStore
        If Damaged Then IsReadOnly = True
        Return Me
    End Function

    ''' <summary>Only the lock on the main key changes, so this takes a moment even for a huge vault.</summary>
    Public Shared Sub ChangePassword(folder As String, oldPassword As String, newPassword As String)
        If String.IsNullOrEmpty(newPassword) Then Throw New ArgumentException(Tr("Type a password."))
        Using k = ReadKey(folder, oldPassword)
            CheckUnused(k, newPassword)
            WriteKeyFiles(folder, k, newPassword)
        End Using
    End Sub

    ''' <summary>
    ''' A second password that opens other files in the same vault. If there is one already, only the password changes and its
    ''' files stay. password must be the main one: a vault opened with the second password cannot tell that it is the second.
    ''' </summary>
    Public Shared Sub SetSecondPassword(folder As String, password As String, second As String)
        If String.IsNullOrEmpty(second) Then Throw New ArgumentException(Tr("Type a password."))
        folder = Path.GetFullPath(folder)
        If password = second Then Throw New ArgumentException(Tr("The second password must be different from the main one."))
        Using k = ReadKey(folder, password), other As New Unlocked With {.Area = 1 - k.Area}
            If k.OtherMaster.AsSpan().ContainsAnyExcept(CByte(0)) Then
                other.Master = CType(k.OtherMaster.Clone(), Byte())
            Else
                other.Master = RandomNumberGenerator.GetBytes(32)
                MakeEmptyList(folder, other.Master, other.Area)
                k.OtherMaster = CType(other.Master.Clone(), Byte())
            End If
            k.OtherSlot = Seal(other, second)
            WriteKeyFiles(folder, k, password)
        End Using
    End Sub

    Private Shared Sub CheckUnused(k As Unlocked, password As String)
        Dim found = OpenSlot(k.OtherSlot, password, Passwords.Iterations)
        If found Is Nothing Then Return
        CryptographicOperations.ZeroMemory(found)
        Throw New ArgumentException(Tr("Choose another password."))
    End Sub

    ''' <summary>What a password gives: the main key it opens and the other one's locked place.</summary>
    Private NotInheritable Class Unlocked
        Implements IDisposable
        Public Master As Byte()
        ''' <summary>The second password's main key; all zeros when there is none, and also when this is the second one.</summary>
        Public OtherMaster As Byte() = New Byte(31) {}
        ''' <summary>0 = first place in vault.key and "index.N", 1 = second place and "index2.N".</summary>
        Public Area As Integer
        Public OtherSlot As Byte()
        Public Sub Dispose() Implements IDisposable.Dispose
            If Master IsNot Nothing Then CryptographicOperations.ZeroMemory(Master)
            CryptographicOperations.ZeroMemory(OtherMaster)
        End Sub
    End Class

    ' vault.key: "KVKY" | version (1) | rounds (4) | two places of 124 bytes: salt (32) | nonce (12) | tag (16) | locked keys (64)
    ' An unused place holds random bytes. Version 1 (test builds) had one place with a single key: salt | nonce | tag | key (32)
    Private Const SlotSize As Integer = 124

    Private Shared Function IndexName(area As Integer) As String
        Return If(area = 0, "index.", "index2.")
    End Function

    Private Shared Function KeyHeader(version As Byte, rounds As Integer) As Byte()
        Dim b(8) As Byte
        KeyMagic.CopyTo(b, 0)
        b(4) = version
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(5), rounds)
        Return b
    End Function

    Private Shared Function Seal(k As Unlocked, password As String) As Byte()
        Dim slot(SlotSize - 1) As Byte, keys = k.Master.Concat(k.OtherMaster).ToArray()
        RandomNumberGenerator.GetBytes(44).CopyTo(slot, 0)
        Dim salt = slot.AsSpan(0, 32).ToArray()
        Dim kek = Passwords.DeriveKey(password, salt, Passwords.Iterations)
        Try
            Dim tag(15) As Byte, sealed(63) As Byte
            Using aes As New AesGcm(kek, 16)
                aes.Encrypt(slot.AsSpan(32, 12).ToArray(), keys, sealed, tag, KeyHeader(2, Passwords.Iterations).Concat(salt).ToArray())
            End Using
            tag.CopyTo(slot, 44)
            sealed.CopyTo(slot, 60)
            Return slot
        Finally
            CryptographicOperations.ZeroMemory(kek)
            CryptographicOperations.ZeroMemory(keys)
        End Try
    End Function

    ''' <summary>The keys in one place of the key file, or Nothing when the password does not open it.</summary>
    Private Shared Function OpenSlot(slot As Byte(), password As String, rounds As Integer) As Byte()
        Dim salt = slot.AsSpan(0, 32).ToArray(), keys(slot.Length - 61) As Byte
        Dim kek = Passwords.DeriveKey(password, salt, rounds)
        Try
            Using aes As New AesGcm(kek, 16)
                aes.Decrypt(slot.AsSpan(32, 12).ToArray(), slot.AsSpan(60).ToArray(), slot.AsSpan(44, 16).ToArray(), keys,
                            KeyHeader(If(slot.Length = SlotSize, CByte(2), CByte(1)), rounds).Concat(salt).ToArray())
            End Using
            Return keys
        Catch ex As AuthenticationTagMismatchException
            Return Nothing
        Finally
            CryptographicOperations.ZeroMemory(kek)
        End Try
    End Function

    Private Shared Sub WriteKeyFiles(folder As String, k As Unlocked, password As String)
        Dim mine = Seal(k, password)
        Dim bytes = KeyHeader(2, Passwords.Iterations).Concat(If(k.Area = 0, mine, k.OtherSlot)).Concat(If(k.Area = 0, k.OtherSlot, mine)).ToArray()
        For Each name In {KeyFile, KeyFile & ".bak"}
            Dim temp = Path.Combine(folder, name & ".new")
            Using fs As New FileStream(temp, FileMode.Create, FileAccess.Write)
                fs.Write(bytes, 0, bytes.Length)
                fs.Flush(True)
            End Using
            File.Move(temp, Path.Combine(folder, name), overwrite:=True)
        Next
    End Sub

    Private Shared Function ReadKey(folder As String, password As String) As Unlocked
        If Not IsVault(folder) Then Throw New VaultException(Tr("There is no BitBunker vault in this folder: {0}", folder))
        If String.IsNullOrEmpty(password) Then Throw New ArgumentException(Tr("Type a password."))
        Dim tried As Byte() = Nothing
        For Each name In {KeyFile, KeyFile & ".bak"}
            Dim file_ = Path.Combine(folder, name)
            If Not File.Exists(file_) Then Continue For
            Dim b = File.ReadAllBytes(file_)
            If tried IsNot Nothing AndAlso b.AsSpan().SequenceEqual(tried) Then Continue For
            If b.Length < 9 OrElse Not b.AsSpan(0, 4).SequenceEqual(KeyMagic) Then Continue For
            If Not (b(4) = 1 AndAlso b.Length = 101) AndAlso Not (b(4) = 2 AndAlso b.Length = 9 + 2 * SlotSize) Then Continue For
            Dim rounds = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(5))
            If rounds < Passwords.Iterations OrElse rounds > Passwords.MaxIterations Then Continue For
            tried = b
            Dim places = If(b(4) = 1, {b.Skip(9).ToArray()}, {b.Skip(9).Take(SlotSize).ToArray(), b.Skip(9 + SlotSize).ToArray()})
            For area = 0 To places.Length - 1
                Dim keys = OpenSlot(places(area), password, rounds)
                If keys Is Nothing Then Continue For
                Dim k As New Unlocked With {.Master = keys.Take(32).ToArray(), .Area = area}
                If keys.Length = 64 Then keys.AsSpan(32).CopyTo(k.OtherMaster)
                k.OtherSlot = If(places.Length = 2, places(1 - area), RandomNumberGenerator.GetBytes(SlotSize))
                CryptographicOperations.ZeroMemory(keys)
                Return k
            Next
        Next
        If tried IsNot Nothing Then Throw New CryptographicException(Tr("Wrong password."))
        Throw New VaultException(Tr("The vault's key file is damaged."))
    End Function

    Private Sub New(folder As String, master As Byte(), area As Integer, isNew As Boolean)
        MyBase.New(New VaultNode With {.Id = Guid.Empty, .IsFolder = True, .Attributes = FileAttributeDirectory, ._children = NewChildren(),
                                       .Created = DateTime.UtcNow.ToFileTimeUtc(), .Modified = .Created, .Accessed = .Created})
        _folder = folder
        _area = area
        _master = CType(master.Clone(), Byte())
        _indexAes = New AesGcm(HKDF.DeriveKey(HashAlgorithmName.SHA256, _master, 32, Encoding.ASCII.GetBytes("index")), 16)
        _nodes(Root.Id) = Root
        Try
            _lockFile = New FileStream(Path.Combine(folder, "vault.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose)
        Catch ex As IOException
            Throw New VaultException(Tr("This vault is already open, here or in another program."), ex)
        End Try
        Try
            If isNew Then
                Directory.CreateDirectory(Path.Combine(folder, "data"))
                WriteSnapshot(1)
            Else
                LoadIndex()
            End If
        Catch
            _index?.Dispose()
            _lockFile.Dispose()
            _indexAes.Dispose()
            CryptographicOperations.ZeroMemory(_master)
            Throw
        End Try
    End Sub

    Private Shared Function NewChildren() As SortedDictionary(Of String, VaultNode)
        Return New SortedDictionary(Of String, VaultNode)(StringComparer.OrdinalIgnoreCase)
    End Function

    ' ---------- the file list (index) ----------
    ' index.N: "KVIX" | generation (8) | records [length (4) | nonce (12) | tag (16) | data]; the generation and the
    ' record's number are part of what is sealed, so records cannot be moved or repeated.
    ' Inside a record: 1 = add/change a file, 2 = delete, 3 = end of the snapshot (with the number of files)

    Private Function IndexPath(generation As Long) As String
        Return Path.Combine(_folder, IndexName(_area) & generation.ToString(Globalization.CultureInfo.InvariantCulture))
    End Function

    Private Shared Function RecordContext(generation As Long, sequence As Long) As Byte()
        Dim b(15) As Byte
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(0), generation)
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(8), sequence)
        Return b
    End Function

    Private Shared Sub WritePut(w As BinaryWriter, n As VaultNode)
        w.Write(CByte(1))
        w.Write(n.Id.ToByteArray())
        w.Write(If(n.Parent Is Nothing, Guid.Empty, n.Parent.Id).ToByteArray())
        w.Write(n.Name)
        w.Write(n.IsFolder)
        w.Write(n.Attributes)
        w.Write(n.Created)
        w.Write(n.Modified)
        w.Write(n.Size)
        w.Write(n.Valid)
    End Sub

    Private Sub AppendRecord(target As FileStream, generation As Long, sequence As Long, plain As Byte())
        Dim cipher(plain.Length - 1) As Byte, tag(15) As Byte, nonce = RandomNumberGenerator.GetBytes(12)
        _indexAes.Encrypt(nonce, plain, cipher, tag, RecordContext(generation, sequence))
        Dim all(31 + cipher.Length) As Byte
        BinaryPrimitives.WriteInt32LittleEndian(all, cipher.Length)
        nonce.CopyTo(all, 4)
        tag.CopyTo(all, 16)
        cipher.CopyTo(all, 32)
        Dim start = target.Position
        Try
            target.Write(all, 0, all.Length)
            target.Flush()
        Catch
            ' e.g. the disk is full: take the half record back, or everything after it would be unreadable
            Try
                target.SetLength(start)
                target.Position = start
            Catch
            End Try
            Throw
        End Try
    End Sub

    ''' <summary>Writes one group of changes to the journal; after a crash either all of them count or none.</summary>
    Private Sub Journal(write As Action(Of BinaryWriter))
        Using ms As New MemoryStream(), w As New BinaryWriter(ms, Encoding.Unicode)
            write(w)
            w.Flush()
            AppendRecord(_index, _generation, _sequence, ms.ToArray())
        End Using
        _sequence += 1
        _indexUnsynced = True
    End Sub

    Private Sub LogNode(n As VaultNode)
        If n.Deleted Then Return
        FlushPiece(n)
        Journal(Sub(w) WritePut(w, n))
        n.MetaDirty = False
    End Sub

    ''' <summary>Writes a fresh, complete file list as the given generation and removes the older one.</summary>
    Private Sub WriteSnapshot(generation As Long)
        Dim temp = Path.Combine(_folder, IndexName(_area) & "new")
        Dim fs As New FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 1 << 16)
        Dim seq As Long = 0
        Try
            fs.Write(IndexMagic, 0, 4)
            Dim gen(7) As Byte
            BinaryPrimitives.WriteInt64LittleEndian(gen, generation)
            fs.Write(gen, 0, 8)
            Using ms As New MemoryStream(), w As New BinaryWriter(ms, Encoding.Unicode)
                Dim count = 0
                Dim queue As New Queue(Of VaultNode)
                queue.Enqueue(Root)
                While queue.Count > 0
                    For Each child In queue.Dequeue().Children.Values
                        WritePut(w, child)
                        count += 1
                        If child.IsFolder Then queue.Enqueue(child)
                        If ms.Length > 1 << 20 Then
                            w.Flush()
                            AppendRecord(fs, generation, seq, ms.ToArray())
                            seq += 1
                            ms.SetLength(0)
                        End If
                    Next
                End While
                w.Write(CByte(3))
                w.Write(count)
                w.Flush()
                AppendRecord(fs, generation, seq, ms.ToArray())
                seq += 1
            End Using
            fs.Flush(True)
            fs.Dispose()
            File.Move(temp, IndexPath(generation), overwrite:=True)
            fs = New FileStream(IndexPath(generation), FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 1 << 12)
            fs.Seek(0, SeekOrigin.End)
        Catch
            fs.Dispose()
            Throw
        End Try
        _index?.Dispose()
        _index = fs
        Dim old = _generation
        _generation = generation
        _sequence = seq
        _snapshotEnd = fs.Length
        _indexUnsynced = False
        If old > 0 AndAlso old <> generation Then File.Delete(IndexPath(old))
    End Sub

    Private Sub LoadIndex()
        Dim generations = Directory.GetFiles(_folder, IndexName(_area) & "*").
            Select(Function(f)
                       Dim g As Long
                       Return If(Long.TryParse(Path.GetExtension(f).TrimStart("."c), Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture, g), g, 0L)
                   End Function).Where(Function(g) g > 0).OrderByDescending(Function(g) g).ToList()
        Dim first = True
        For Each g In generations
            If TryLoad(g) Then
                ' an older list than the newest one: usable, but not to be written to
                If Not first Then Damaged = True
                If Not Damaged Then
                    For Each old In generations.Where(Function(x) x < g)
                        Try
                            File.Delete(IndexPath(old))
                        Catch ex As IOException
                        End Try
                    Next
                End If
                Return
            End If
            first = False
        Next
        Throw New VaultException(Tr("The vault's file list is missing or damaged."))
    End Sub

    Private Function TryLoad(generation As Long) As Boolean
        _nodes.Clear()
        Root.Children.Clear()
        _nodes(Root.Id) = Root
        Damaged = False
        Dim fs As New FileStream(IndexPath(generation), FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 1 << 16)
        Dim snapshotDone = False, good = 0L, seq = 0L
        Try
            Dim head(IndexHeaderSize - 1) As Byte
            If fs.ReadAtLeast(head, head.Length, False) < head.Length OrElse Not head.AsSpan(0, 4).SequenceEqual(IndexMagic) OrElse
               BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(4)) <> generation Then Return False
            good = fs.Position
            While fs.Position < fs.Length
                Dim plain = ReadRecord(fs, generation, seq)
                If plain Is Nothing Then
                    Damaged = Not IsTornTail(fs, good)
                    Exit While
                End If
                Try
                    If Apply(plain) Then
                        snapshotDone = True
                        _snapshotEnd = fs.Position
                    End If
                Catch ex As Exception When TypeOf ex Is EndOfStreamException OrElse TypeOf ex Is InvalidDataException
                    Damaged = True
                    Exit While
                End Try
                good = fs.Position
                seq += 1
            End While
            If Not snapshotDone Then Return False
            If Not Damaged AndAlso good < fs.Length Then fs.SetLength(good)      ' an unfinished last record after a crash
            fs.Position = good
            _index = fs
            _generation = generation
            _sequence = seq
            fs = Nothing
            Return True
        Finally
            fs?.Dispose()
        End Try
    End Function

    Private Function ReadRecord(fs As FileStream, generation As Long, seq As Long) As Byte()
        Dim head(31) As Byte
        If fs.ReadAtLeast(head, 32, False) < 32 Then Return Nothing
        Dim length = BinaryPrimitives.ReadInt32LittleEndian(head)
        If length <= 0 OrElse length > MaxRecord OrElse length > fs.Length - fs.Position Then Return Nothing
        Dim cipher(length - 1) As Byte, plain(length - 1) As Byte
        fs.ReadExactly(cipher, 0, length)
        Try
            _indexAes.Decrypt(head.AsSpan(4, 12).ToArray(), cipher, head.AsSpan(16, 16).ToArray(), plain, RecordContext(generation, seq))
            Return plain
        Catch ex As AuthenticationTagMismatchException
            Return Nothing
        End Try
    End Function

    ''' <summary>
    ''' A crash can only spoil the end: a record that is cut off or is the very last one, or a stretch of zeros.
    ''' Anything else means damage in the middle.
    ''' </summary>
    Private Shared Function IsTornTail(fs As FileStream, start As Long) As Boolean
        fs.Position = start
        Dim head(3) As Byte
        If fs.ReadAtLeast(head, 4, False) < 4 Then Return True
        Dim length = BinaryPrimitives.ReadInt32LittleEndian(head)
        If length > 0 AndAlso length <= MaxRecord AndAlso start + 32 + length >= fs.Length Then Return True
        fs.Position = start
        Dim buffer(65535) As Byte
        Dim n = fs.Read(buffer, 0, buffer.Length)
        While n > 0
            If buffer.AsSpan(0, n).ContainsAnyExcept(CByte(0)) Then Return False
            n = fs.Read(buffer, 0, buffer.Length)
        End While
        Return True
    End Function

    ''' <summary>Replays one record; True when it held the end of the snapshot.</summary>
    Private Function Apply(plain As Byte()) As Boolean
        Dim ended = False
        Using ms As New MemoryStream(plain, False), r As New BinaryReader(ms, Encoding.Unicode)
            While ms.Position < ms.Length
                Select Case r.ReadByte()
                    Case 1
                        Dim id = New Guid(r.ReadBytes(16)), parentId = New Guid(r.ReadBytes(16)), name = r.ReadString()
                        Dim isFolder = r.ReadBoolean()
                        Dim parent As VaultNode = Nothing, n As VaultNode = Nothing
                        If Not _nodes.TryGetValue(parentId, parent) OrElse Not parent.IsFolder OrElse id = Guid.Empty OrElse name = "" Then Throw New InvalidDataException()
                        If Not _nodes.TryGetValue(id, n) Then
                            n = New VaultNode With {.Id = id, .IsFolder = isFolder}
                            If isFolder Then n._children = NewChildren()
                            _nodes(id) = n
                        Else
                            n.Parent.Children.Remove(n.Name)
                        End If
                        n.Name = name
                        n.Parent = parent
                        n.Attributes = r.ReadUInt32()
                        n.Created = r.ReadInt64()
                        n.Modified = r.ReadInt64()
                        n.Accessed = n.Modified
                        n.Size = r.ReadInt64()
                        n.Valid = r.ReadInt64()
                        parent.Children(name) = n
                    Case 2
                        Dim n As VaultNode = Nothing
                        If Not _nodes.TryGetValue(New Guid(r.ReadBytes(16)), n) Then Throw New InvalidDataException()
                        n.Parent.Children.Remove(n.Name)
                        _nodes.Remove(n.Id)
                    Case 3
                        If r.ReadInt32() <> _nodes.Count - 1 Then Throw New InvalidDataException()
                        ended = True
                    Case Else
                        Throw New InvalidDataException()
                End Select
            End While
        End Using
        Return ended
    End Function

    ' ---------- contents ----------

    Private Function DataPath(id As Guid) As String
        Dim name = id.ToString("N")
        Return Path.Combine(_folder, "data", name.Substring(0, 2), name)
    End Function

    Private Function PieceContext(index As Long, length As Integer) As Byte()
        Dim b(11) As Byte
        BinaryPrimitives.WriteInt64LittleEndian(b, index)
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), length)
        Return b
    End Function

    Private Sub EnsureKey(n As VaultNode)
        If n.Aes Is Nothing Then n.Aes = New AesGcm(HKDF.DeriveKey(HashAlgorithmName.SHA256, _master, 32, n.Id.ToByteArray()), 16)
        If n.Chunk Is Nothing Then n.Chunk = New Byte(PieceSize - 1) {}
    End Sub

    Private Function OpenData(n As VaultNode, create As Boolean) As FileStream
        If n.Data Is Nothing Then
            Dim p = DataPath(n.Id)
            If create Then Directory.CreateDirectory(Path.GetDirectoryName(p))
            If Not create AndAlso Not File.Exists(p) Then Throw New CryptographicException(Tr("Part of the vault is missing: {0}", n.Name))
            ' no buffering here: every piece is read and written whole
            n.Data = New FileStream(p, If(create, FileMode.OpenOrCreate, FileMode.Open), If(IsReadOnly, FileAccess.Read, FileAccess.ReadWrite), FileShare.Read, 1)
        End If
        Return n.Data
    End Function

    ''' <summary>Brings a piece into the file's one-piece cache.</summary>
    Private Sub LoadPiece(n As VaultNode, index As Long, willReplaceAll As Boolean)
        If n.ChunkIndex = index Then Return
        FlushPiece(n)
        EnsureKey(n)
        n.ChunkIndex = -1
        Dim start = index * PieceSize
        If willReplaceAll OrElse start >= n.Valid Then
            Array.Clear(n.Chunk)
        Else
            Dim data = OpenData(n, create:=False)
            data.Position = index * Stride
            Dim raw(Stride - 1) As Byte
            Dim got = data.ReadAtLeast(raw, Stride, False)
            Dim length = If(got >= PieceHeader, BinaryPrimitives.ReadInt32LittleEndian(raw), -1)
            Dim needed = CInt(Math.Min(PieceSize, n.Valid - start))
            If length < needed OrElse length > PieceSize OrElse got < PieceHeader + length Then Throw New CryptographicException(Tr("Part of the vault is damaged: {0}", n.Name))
            Dim plain(length - 1) As Byte
            Try
                n.Aes.Decrypt(raw.AsSpan(4, 12).ToArray(), raw.AsSpan(PieceHeader, length).ToArray(), raw.AsSpan(16, 16).ToArray(), plain, PieceContext(index, length))
            Catch ex As AuthenticationTagMismatchException
                Throw New CryptographicException(Tr("Part of the vault is damaged: {0}", n.Name), ex)
            End Try
            Array.Clear(n.Chunk)
            plain.CopyTo(n.Chunk, 0)
        End If
        n.ChunkIndex = index
    End Sub

    Private Sub FlushPiece(n As VaultNode)
        If Not n.ChunkDirty Then Return
        Dim start = n.ChunkIndex * PieceSize
        Dim length = CInt(Math.Min(PieceSize, n.Valid - start))
        If length > 0 AndAlso Not n.Deleted Then
            Dim all(PieceHeader + length - 1) As Byte, cipher(length - 1) As Byte, tag(15) As Byte
            Dim nonce = RandomNumberGenerator.GetBytes(12)
            n.Aes.Encrypt(nonce, n.Chunk.AsSpan(0, length).ToArray(), cipher, tag, PieceContext(n.ChunkIndex, length))
            BinaryPrimitives.WriteInt32LittleEndian(all, length)
            nonce.CopyTo(all, 4)
            tag.CopyTo(all, 16)
            cipher.CopyTo(all, PieceHeader)
            Dim data = OpenData(n, create:=True)
            data.Position = n.ChunkIndex * Stride
            data.Write(all, 0, all.Length)
            n.DataUnsynced = True
        End If
        n.ChunkDirty = False
    End Sub

    Private Sub CloseData(n As VaultNode)
        If n.DataUnsynced AndAlso Not n.Deleted Then _unsynced.Add(n.Id)
        n.DataUnsynced = False
        n.Data?.Dispose()
        n.Data = Nothing
        n.Aes?.Dispose()
        n.Aes = Nothing
        If n.Chunk IsNot Nothing Then CryptographicOperations.ZeroMemory(n.Chunk)
        n.Chunk = Nothing
        n.ChunkIndex = -1
        n.ChunkDirty = False
    End Sub

    ' ---------- operations ----------

    Private Sub Begin(Optional writing As Boolean = False)
        ObjectDisposedException.ThrowIf(_disposed, Me)
        If writing AndAlso IsReadOnly Then Throw New UnauthorizedAccessException(Tr("The vault is open as read-only."))
        LastUsed = DateTime.UtcNow
    End Sub

    ''' <summary>A file or folder by path ("\Photos\a.jpg"; upper/lower case does not matter), or Nothing.</summary>
    Public Overrides Function Find(path_ As String) As VaultNode
        SyncLock _lock
            Begin()
            Dim n = Root
            For Each part In path_.Split("\"c, StringSplitOptions.RemoveEmptyEntries)
                If Not n.IsFolder OrElse Not n.Children.TryGetValue(part, n) Then Return Nothing
            Next
            Return n
        End SyncLock
    End Function

    Public Overrides Function List(folder As VaultNode) As VaultNode()
        SyncLock _lock
            Begin()
            Return folder.Children.Values.ToArray()
        End SyncLock
    End Function

    Public Shared Sub Split(path_ As String, ByRef parent As String, ByRef name As String)
        Dim p = path_.TrimEnd("\"c)
        Dim i = p.LastIndexOf("\"c)
        parent = If(i <= 0, "\", p.Substring(0, i))
        name = p.Substring(i + 1)
    End Sub

    Public Overrides Function CreateNode(path_ As String, isFolder As Boolean, Optional attributes As UInteger = 0) As VaultNode
        SyncLock _lock
            Begin(writing:=True)
            Dim parentPath = "", name = ""
            Split(path_, parentPath, name)
            Dim parent = Find(parentPath)
            If parent Is Nothing OrElse Not parent.IsFolder Then Throw New DirectoryNotFoundException(parentPath)
            If name = "" OrElse name.Length > 255 OrElse name = "." OrElse name = ".." OrElse name.IndexOfAny({"/"c, ":"c, ChrW(0)}) >= 0 Then Throw New ArgumentException(name)
            If parent.Children.ContainsKey(name) Then Throw New IOException(Tr("There is already a file with this name: {0}", name))
            Dim now = DateTime.UtcNow.ToFileTimeUtc()
            Dim n As New VaultNode With {.Id = Guid.NewGuid(), .Parent = parent, .Name = name, .IsFolder = isFolder, .Created = now, .Modified = now, .Accessed = now,
                                         .Attributes = If(isFolder, (attributes And Not FileAttributeArchive) Or FileAttributeDirectory, attributes Or FileAttributeArchive)}
            If isFolder Then n._children = NewChildren()
            Journal(Sub(w) WritePut(w, n))
            parent.Children(name) = n
            _nodes(n.Id) = n
            Touch(parent)
            Return n
        End SyncLock
    End Function

    Private Shared Sub Touch(folder As VaultNode)
        folder.Modified = DateTime.UtcNow.ToFileTimeUtc()
        ' written with the next snapshot or change of the folder; not worth a journal record each time
    End Sub

    ''' <summary>Every OpenNode needs a CloseNode.</summary>
    Public Overrides Sub OpenNode(n As VaultNode)
        SyncLock _lock
            Begin()
            n.Handles_ += 1
            _open.Add(n)
        End SyncLock
    End Sub

    Public Overrides Sub CloseNode(n As VaultNode)
        SyncLock _lock
            If _disposed Then Return
            n.Handles_ -= 1
            If n.Handles_ > 0 Then Return
            n.Handles_ = 0
            Try
                SaveNode(n)
            Finally
                _open.Remove(n)
                CloseData(n)
            End Try
            If n.Deleted Then RemoveData(n)
        End SyncLock
    End Sub

    ''' <summary>Runs an action on a file that may not be open yet.</summary>
    Private Sub WithOpen(n As VaultNode, action As Action)
        OpenNode(n)
        Try
            action()
        Finally
            CloseNode(n)
        End Try
    End Sub

    Private Sub SaveNode(n As VaultNode)
        If IsReadOnly OrElse n.Deleted Then Return
        If n.ChunkDirty OrElse n.MetaDirty Then LogNode(n)
    End Sub

    Public Overrides Function Read(n As VaultNode, offset As Long, buffer As Byte(), start As Integer, count As Integer) As Integer
        SyncLock _lock
            Begin()
            If offset < 0 Then Throw New ArgumentOutOfRangeException(NameOf(offset))
            If offset >= n.Size Then Return 0
            count = CInt(Math.Min(count, n.Size - offset))
            Dim done = 0
            While done < count
                Dim pos = offset + done
                If pos >= n.Valid Then
                    Array.Clear(buffer, start + done, count - done)
                    Exit While
                End If
                Dim index = pos \ PieceSize, inside = CInt(pos Mod PieceSize)
                Dim take = CInt(Math.Min(Math.Min(count - done, PieceSize - inside), n.Valid - pos))
                LoadPiece(n, index, False)
                Array.Copy(n.Chunk, inside, buffer, start + done, take)
                done += take
            End While
            If n.Handles_ = 0 Then CloseData(n)      ' read without OpenNode: keep nothing open
            Return count
        End SyncLock
    End Function

    ''' <summary>Writes at an offset; the file grows as needed.</summary>
    Public Overrides Sub Write(n As VaultNode, offset As Long, buffer As Byte(), start As Integer, count As Integer)
        SyncLock _lock
            Begin(writing:=True)
            If offset < 0 Then Throw New ArgumentOutOfRangeException(NameOf(offset))
            If count = 0 Then Return
            If offset > n.Valid Then FillZeros(n, offset)
            WriteCore(n, offset, buffer, start, count)
            n.Modified = DateTime.UtcNow.ToFileTimeUtc()
            If n.Handles_ = 0 Then
                ' written without OpenNode: save it now and keep nothing open
                SaveNode(n)
                CloseData(n)
            End If
        End SyncLock
    End Sub

    Public Overrides Sub Append(n As VaultNode, buffer As Byte(), start As Integer, count As Integer)
        SyncLock _lock
            Write(n, n.Size, buffer, start, count)
        End SyncLock
    End Sub

    Private Sub FillZeros(n As VaultNode, upTo As Long)
        Dim zeros(PieceSize - 1) As Byte
        While n.Valid < upTo
            WriteCore(n, n.Valid, zeros, 0, CInt(Math.Min(PieceSize - n.Valid Mod PieceSize, upTo - n.Valid)))
        End While
    End Sub

    Private Sub WriteCore(n As VaultNode, offset As Long, buffer As Byte(), start As Integer, count As Integer)
        Dim done = 0
        While done < count
            Dim pos = offset + done
            Dim index = pos \ PieceSize, inside = CInt(pos Mod PieceSize)
            Dim take = Math.Min(count - done, PieceSize - inside)
            LoadPiece(n, index, willReplaceAll:=inside = 0 AndAlso pos + take >= n.Valid OrElse take = PieceSize)
            Dim endPos = pos + take
            If endPos > n.Valid Then
                ' take the room on the disk now, so "disk full" is reported to the program that is writing
                Dim data = OpenData(n, create:=True)
                Dim room = index * Stride + PieceHeader + inside + take
                If data.Length < room Then data.SetLength(room)
            End If
            Array.Copy(buffer, start + done, n.Chunk, inside, take)
            n.ChunkDirty = True
            n.MetaDirty = True
            If endPos > n.Valid Then n.Valid = endPos
            If endPos > n.Size Then n.Size = endPos
            done += take
        End While
    End Sub

    Public Overrides Sub SetSize(n As VaultNode, size As Long)
        SyncLock _lock
            Begin(writing:=True)
            If size < 0 Then Throw New ArgumentOutOfRangeException(NameOf(size))
            If size = n.Size Then Return
            n.Modified = DateTime.UtcNow.ToFileTimeUtc()
            If size >= n.Valid Then
                n.Size = size
                If n.Handles_ > 0 Then n.MetaDirty = True Else LogNode(n)
                Return
            End If
            Dim pieces = (size + PieceSize - 1) \ PieceSize
            If n.ChunkIndex >= pieces Then
                n.ChunkIndex = -1
                n.ChunkDirty = False
            End If
            n.Size = size
            n.Valid = size
            WithOpen(n, Sub()
                            LogNode(n)            ' first the list, then the contents: a crash in between only leaves unused bytes
                            If File.Exists(DataPath(n.Id)) Then
                                Dim data = OpenData(n, create:=False)
                                If data.Length > pieces * Stride Then data.SetLength(pieces * Stride)
                            End If
                        End Sub)
        End SyncLock
    End Sub

    ''' <summary>Nothing = leave as it is. Times are FILETIME values.</summary>
    Public Overrides Sub SetInfo(n As VaultNode, attributes As UInteger?, created As Long?, modified As Long?, Optional accessed As Long? = Nothing)
        SyncLock _lock
            Begin(writing:=True)
            If accessed.HasValue Then n.Accessed = accessed.Value
            If attributes.HasValue Then n.Attributes = If(n.IsFolder, attributes.Value Or FileAttributeDirectory, attributes.Value And Not FileAttributeDirectory)
            If created.HasValue Then n.Created = created.Value
            If modified.HasValue Then n.Modified = modified.Value
            If n IsNot Root AndAlso (attributes.HasValue OrElse created.HasValue OrElse modified.HasValue) Then
                If n.Handles_ > 0 Then n.MetaDirty = True Else LogNode(n)
            End If
        End SyncLock
    End Sub

    ''' <summary>Deletes a file or an empty folder. A file that is still open keeps working until it is closed.</summary>
    Public Overrides Sub Delete(n As VaultNode)
        SyncLock _lock
            Begin(writing:=True)
            If n Is Root Then Throw New UnauthorizedAccessException()
            If n.Deleted Then Return
            If n.IsFolder AndAlso n.Children.Count > 0 Then Throw New IOException(Tr("The folder is not empty: {0}", n.Name))
            Journal(Sub(w)
                        w.Write(CByte(2))
                        w.Write(n.Id.ToByteArray())
                    End Sub)
            Forget(n)
            Touch(n.Parent)
        End SyncLock
    End Sub

    Private Sub Forget(n As VaultNode)
        n.Parent.Children.Remove(n.Name)
        _nodes.Remove(n.Id)
        n.Deleted = True
        n.MetaDirty = False
        If n.Handles_ = 0 Then RemoveData(n)
    End Sub

    Private Sub RemoveData(n As VaultNode)
        If n.IsFolder Then Return
        Try
            File.Delete(DataPath(n.Id))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ' unused and unreadable without the key: it only takes space
        End Try
    End Sub

    Public Overrides Sub DeleteTree(n As VaultNode)
        SyncLock _lock
            If n.IsFolder Then
                For Each child In n.Children.Values.ToArray()
                    DeleteTree(child)
                Next
            End If
            Delete(n)
        End SyncLock
    End Sub

    Public Overrides Sub Rename(n As VaultNode, newPath As String, replace As Boolean)
        SyncLock _lock
            Begin(writing:=True)
            If n Is Root Then Throw New UnauthorizedAccessException()
            Dim parentPath = "", name = ""
            Split(newPath, parentPath, name)
            Dim parent = Find(parentPath)
            If parent Is Nothing OrElse Not parent.IsFolder Then Throw New DirectoryNotFoundException(parentPath)
            If name = "" OrElse name.Length > 255 OrElse name = "." OrElse name = ".." OrElse name.IndexOfAny({"/"c, ":"c, ChrW(0)}) >= 0 Then Throw New ArgumentException(name)
            Dim up = parent
            While up IsNot Nothing
                If up Is n Then Throw New IOException(Tr("A folder cannot be moved into itself."))
                up = up.Parent
            End While
            Dim existing As VaultNode = Nothing
            If parent.Children.TryGetValue(name, existing) AndAlso existing IsNot n Then
                If Not replace OrElse existing.IsFolder Then Throw New IOException(Tr("There is already a file with this name: {0}", name))
            Else
                existing = Nothing
            End If
            FlushPiece(n)
            Dim oldParent = n.Parent, oldName = n.Name
            n.Parent = parent
            n.Name = name
            Try
                Journal(Sub(w)
                            If existing IsNot Nothing Then
                                w.Write(CByte(2))
                                w.Write(existing.Id.ToByteArray())
                            End If
                            WritePut(w, n)
                        End Sub)
            Catch
                n.Parent = oldParent
                n.Name = oldName
                Throw
            End Try
            If existing IsNot Nothing Then Forget(existing)
            oldParent.Children.Remove(oldName)
            parent.Children(name) = n
            Touch(oldParent)
            Touch(parent)
        End SyncLock
    End Sub

    Public Overrides Sub Flush(n As VaultNode)
        SyncLock _lock
            Begin()
            SaveNode(n)
            SyncToDisk(n)
            SyncIndex()
        End SyncLock
    End Sub

    Private Shared Sub SyncToDisk(n As VaultNode)
        If n.DataUnsynced AndAlso n.Data IsNot Nothing Then n.Data.Flush(True)
        n.DataUnsynced = False
    End Sub

    Private Sub SyncClosed()
        For Each id In _unsynced
            Dim p = DataPath(id)
            If Not _nodes.ContainsKey(id) OrElse Not File.Exists(p) Then Continue For
            Try
                Using fs As New FileStream(p, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1)
                    fs.Flush(True)
                End Using
            Catch ex As IOException
                ' open again right now: that handle takes care of it
            End Try
        Next
        _unsynced.Clear()
    End Sub

    Private Sub SyncIndex()
        If _indexUnsynced Then _index.Flush(True)
        _indexUnsynced = False
    End Sub

    ''' <summary>Called every few seconds: everything written so far reaches the disk. Contents first, then the list.</summary>
    Public Overrides Sub Sync()
        SyncLock _lock
            If _disposed OrElse IsReadOnly Then Return
            For Each n In _open.ToArray()
                SaveNode(n)
                SyncToDisk(n)
            Next
            SyncClosed()
            SyncIndex()
            If _index.Length - _snapshotEnd > Math.Max(4L << 20, _snapshotEnd * 2) Then WriteSnapshot(_generation + 1)
        End SyncLock
    End Sub

    Public Overrides Sub Dispose()
        SyncLock _lock
            If _disposed Then Return
            Dim problem As Exception = Nothing
            For Each n In _open.ToArray()
                Try
                    SaveNode(n)
                    SyncToDisk(n)
                Catch ex As Exception
                    problem = ex
                End Try
                CloseData(n)
                If n.Deleted Then RemoveData(n)
            Next
            _open.Clear()
            Try
                If Not IsReadOnly AndAlso _index IsNot Nothing Then
                    SyncClosed()
                    SyncIndex()
                    ' tidy up only when there is something to tidy: fewer writes to the disk
                    If _index.Length - _snapshotEnd > 256 * 1024 Then WriteSnapshot(_generation + 1)
                End If
            Catch ex As Exception
                problem = If(problem, ex)
            End Try
            _disposed = True
            _index?.Dispose()
            _lockFile?.Dispose()
            _indexAes.Dispose()
            CryptographicOperations.ZeroMemory(_master)
            If problem IsNot Nothing Then Throw New VaultException(Tr("Not everything could be saved in the vault: {0}", problem.Message), problem)
        End SyncLock
    End Sub

    ' ---------- copying in and out (works without the drive) ----------

    ''' <summary>
    ''' Reads every file and checks every piece against its seal. Returns the paths of the files that are damaged or missing.
    ''' </summary>
    Public Function Check(progress As IProgress(Of Long), token As CancellationToken) As (Files As Integer, Bad As List(Of String))
        Dim all As New List(Of VaultNode), bad As New List(Of String)
        Dim walk As Action(Of VaultNode) = Sub(folder)
                                               For Each n In List(folder)
                                                   If n.IsFolder Then walk(n) Else all.Add(n)
                                               Next
                                           End Sub
        walk(Root)
        Dim buffer((1 << 20) - 1) As Byte, done = 0L
        For Each n In all
            token.ThrowIfCancellationRequested()
            If n.Deleted Then Continue For
            OpenNode(n)
            Try
                Dim pos = 0L
                While pos < n.Size
                    token.ThrowIfCancellationRequested()
                    Dim got = Read(n, pos, buffer, 0, buffer.Length)
                    If got = 0 Then Exit While
                    pos += got
                    done += got
                    progress?.Report(done)
                End While
            Catch ex As CryptographicException
                bad.Add(n.FullPath)
                Log.Write("Vault check: damaged file", ex)
            Finally
                CloseNode(n)
            End Try
        Next
        Return (all.Count, bad)
    End Function

    ''' <summary>Copies a file or a folder from the disk into a vault folder. A name that exists gets a number.</summary>
    Public Sub Import(source As String, target As VaultNode, progress As IProgress(Of Long), token As CancellationToken, Optional skipped As List(Of String) = Nothing)
        Dim done = 0L
        ImportInto(source, target, progress, token, skipped, done)
        Sync()
    End Sub

    Private Sub ImportInto(source As String, target As VaultNode, progress As IProgress(Of Long), token As CancellationToken, skipped As List(Of String), ByRef done As Long)
        token.ThrowIfCancellationRequested()
        Dim info As FileSystemInfo = If(Directory.Exists(source), CType(New DirectoryInfo(source), FileSystemInfo), New FileInfo(source))
        If info.Attributes.HasFlag(FileAttributes.ReparsePoint) AndAlso info.LinkTarget IsNot Nothing Then
            skipped?.Add(source)
            Return
        End If
        Dim keep = CUInt(info.Attributes And (FileAttributes.Hidden Or FileAttributes.System Or FileAttributes.ReadOnly))
        Dim path_ = target.FullPath.TrimEnd("\"c) & "\" & FreeName(target, info.Name)
        If TypeOf info Is DirectoryInfo Then
            Dim folder = CreateNode(path_, True, keep)
            For Each child In DirectCast(info, DirectoryInfo).EnumerateFileSystemInfos()
                ImportInto(child.FullName, folder, progress, token, skipped, done)
            Next
            SetInfo(folder, Nothing, info.CreationTimeUtc.ToFileTimeUtc(), info.LastWriteTimeUtc.ToFileTimeUtc())
            Return
        End If
        Dim n As VaultNode = Nothing, complete = False
        Using fs As New FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1)
            n = CreateNode(path_, False, keep)
            Try
                OpenNode(n)
                Try
                    Dim buffer((1 << 20) - 1) As Byte, pos = 0L
                    Dim got = fs.Read(buffer, 0, buffer.Length)
                    While got > 0
                        token.ThrowIfCancellationRequested()
                        Write(n, pos, buffer, 0, got)
                        pos += got
                        done += got
                        progress?.Report(done)
                        got = fs.Read(buffer, 0, buffer.Length)
                    End While
                    SetInfo(n, Nothing, info.CreationTimeUtc.ToFileTimeUtc(), info.LastWriteTimeUtc.ToFileTimeUtc())
                Finally
                    CloseNode(n)
                End Try
                complete = True
            Finally
                If Not complete Then Delete(n)      ' no half files
            End Try
        End Using
    End Sub

    ''' <summary>Copies a file or folder from another open store straight into this vault; nothing is written unencrypted.</summary>
    Public Sub ImportFrom(source As FileStore, n As VaultNode, target As VaultNode, progress As IProgress(Of Long), token As CancellationToken)
        Dim done = 0L
        ImportNode(source, n, target, progress, token, done)
        Sync()
    End Sub

    Private Sub ImportNode(source As FileStore, n As VaultNode, target As VaultNode, progress As IProgress(Of Long), token As CancellationToken, ByRef done As Long)
        token.ThrowIfCancellationRequested()
        Dim path_ = target.FullPath.TrimEnd("\"c) & "\" & FreeName(target, n.Name)
        If n.IsFolder Then
            Dim folder = CreateNode(path_, True)
            For Each child In source.List(n)
                ImportNode(source, child, folder, progress, token, done)
            Next
            SetInfo(folder, Nothing, n.Created, n.Modified)
            Return
        End If
        Dim copy = CreateNode(path_, False), complete = False
        Try
            source.OpenNode(n)
            Try
                OpenNode(copy)
                Try
                    Dim buffer((1 << 20) - 1) As Byte, pos = 0L
                    Dim got = source.Read(n, pos, buffer, 0, buffer.Length)
                    While got > 0
                        token.ThrowIfCancellationRequested()
                        Write(copy, pos, buffer, 0, got)
                        pos += got
                        done += got
                        progress?.Report(done)
                        got = source.Read(n, pos, buffer, 0, buffer.Length)
                    End While
                    If pos <> n.Size Then Throw New EndOfStreamException()
                    SetInfo(copy, Nothing, n.Created, n.Modified)
                Finally
                    CloseNode(copy)
                End Try
            Finally
                source.CloseNode(n)
            End Try
            complete = True
        Finally
            If Not complete Then Delete(copy)      ' no half files
        End Try
    End Sub

    Private Function FreeName(target As VaultNode, name As String) As String
        SyncLock _lock
            If Not target.Children.ContainsKey(name) Then Return name
            Dim i = 2
            While target.Children.ContainsKey(Path.GetFileNameWithoutExtension(name) & " (" & i & ")" & Path.GetExtension(name))
                i += 1
            End While
            Return Path.GetFileNameWithoutExtension(name) & " (" & i & ")" & Path.GetExtension(name)
        End SyncLock
    End Function
End Class
