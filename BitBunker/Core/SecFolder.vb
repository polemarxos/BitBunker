Option Strict On
Option Explicit On

Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text

''' <summary>
''' An encrypted folder with .sec files, opened read-only and decrypted in memory.
'''   every file: salt (16) | start of the counter (16) | check (4) | contents, AES-256-CTR
'''   key: PBKDF2-SHA256 with 100001 rounds, or PBKDF2-SHA1 with 1024 in old ones
'''   names: base64url; a file of 36 bytes named ".key" belongs to the format itself
''' In older folders the check is four known bytes and the names use the same cipher. Newer ones use something else for both,
''' which is not known yet: there the contents say whether the password is right, and files get new names by their type.
''' The older layout was learned from sec-decryptor (MIT licence, https://github.com/OK111/sec-decryptor); no code was copied.
''' The format has no seal, so damaged contents cannot be noticed.
''' </summary>
Public NotInheritable Class SecFolder
    Inherits FileStore

    Private Const HeaderSize As Integer = 36
    Private Const DirectoryAttribute As UInteger = &H10UI
    Private Const ReadOnlyFile As UInteger = &H21UI          ' read-only + archive
    Private Shared ReadOnly KnownCheck As Byte() = {&H4, &HA, &HFE, &H37}

    Private NotInheritable Class Item
        Public Path As String
        Public Head As Byte()
        Public Start As Byte()
        Public Size As Long
        Public Aes As Aes
        Public Kind As FileKind
        Public Known As Boolean
        Public Stream As FileStream
    End Class

    Private ReadOnly _lock As New Object()
    Private ReadOnly _folder As String
    Private ReadOnly _items As New Dictionary(Of VaultNode, Item)
    Private ReadOnly _keys As New Dictionary(Of String, Aes())
    Private ReadOnly _open As New HashSet(Of VaultNode)
    Private _disposed As Boolean

    ''' <summary>False when files got new names, because the real ones could not be read.</summary>
    Public ReadOnly Property NamesKnown As Boolean = True
    ''' <summary>Files in the folder that are not encrypted like this and are therefore not shown.</summary>
    Public ReadOnly Property Skipped As Integer

    Public Overrides ReadOnly Property Folder As String
        Get
            Return _folder
        End Get
    End Property

    Public Overrides ReadOnly Property OpenFiles As Integer
        Get
            SyncLock _lock
                Return _open.Where(Function(n) Not n.IsFolder).Count()
            End SyncLock
        End Get
    End Property

    Private Shared Function DecodeName(name As String) As Byte()
        If name.Length < 2 OrElse name.Length Mod 4 = 1 OrElse Not name.All(Function(c) Char.IsAsciiLetterOrDigit(c) OrElse c = "-"c OrElse c = "_"c) Then Return Nothing
        Try
            Return Convert.FromBase64String(name.Replace("-"c, "+"c).Replace("_"c, "/"c).PadRight(((name.Length + 3) \ 4) * 4, "="c))
        Catch ex As FormatException
            Return Nothing
        End Try
    End Function

    ''' <summary>The folder holds the small key file, whose name is ".key" encrypted.</summary>
    Public Shared Function IsSecFolder(folder As String) As Boolean
        If folder = "" OrElse Not Directory.Exists(folder) Then Return False
        Try
            Return New DirectoryInfo(folder).EnumerateFiles().Any(Function(f)
                                                                      If f.Length <> HeaderSize Then Return False
                                                                      Dim n = DecodeName(f.Name)
                                                                      Return n IsNot Nothing AndAlso (n.Length = 4 OrElse n.Length = 20)
                                                                  End Function)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return False
        End Try
    End Function

    Public Sub New(folder As String, password As String)
        MyBase.New(NewFolder(""))
        _folder = Path.GetFullPath(folder)
        IsReadOnly = True
        If String.IsNullOrEmpty(password) Then Throw New ArgumentException(Tr("Type a password."))
        If Not IsSecFolder(_folder) Then Throw New VaultException(Tr("This is not an encrypted .sec folder: {0}", folder))
        Dim secret = Encoding.UTF8.GetBytes(password)
        Try
            Dim all As New List(Of Item)
            Collect(New DirectoryInfo(_folder), all)
            For Each i In all
                Unlock(i, secret)
            Next
            ' the known check settles it; otherwise some contents must make sense, clearly enough for the number of files tried
            Dim needed = 20 + CInt(Math.Log2(all.Count + 1))
            If Not all.Any(Function(i) i.Known OrElse i.Kind.Bits >= needed) Then
                Throw New CryptographicException(Tr("Wrong password, or the folder has only files of a kind BitBunker does not know."))
            End If
            Dim container = all.FirstOrDefault(Function(i) i.Known AndAlso Path.GetDirectoryName(i.Path) = _folder)
            Fill(New DirectoryInfo(_folder), Root, all.ToDictionary(Function(i) i.Path), container)
        Catch
            Dispose()
            Throw
        Finally
            CryptographicOperations.ZeroMemory(secret)
        End Try
    End Sub

    Private Shared Function NewFolder(name As String) As VaultNode
        Return New VaultNode With {.Id = Guid.NewGuid(), .Name = name, .IsFolder = True, .Attributes = DirectoryAttribute,
                                   ._children = New SortedDictionary(Of String, VaultNode)(StringComparer.OrdinalIgnoreCase)}
    End Function

    Private Sub Collect(dir As DirectoryInfo, all As List(Of Item))
        For Each f In dir.EnumerateFiles()
            If f.Length < HeaderSize OrElse DecodeName(f.Name) Is Nothing Then
                _Skipped += 1
                Continue For
            End If
            Dim head(HeaderSize - 1) As Byte
            Using fs As New FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1)
                fs.ReadExactly(head, 0, HeaderSize)
            End Using
            all.Add(New Item With {.Path = f.FullName, .Head = head, .Start = head.AsSpan(16, 16).ToArray(), .Size = f.Length - HeaderSize})
        Next
        For Each d In dir.EnumerateDirectories()
            If d.LinkTarget Is Nothing Then Collect(d, all)
        Next
    End Sub

    ''' <summary>Finds which of the two kinds of key fits this file, and what the file is.</summary>
    Private Sub Unlock(i As Item, secret As Byte())
        Dim salt = Convert.ToHexString(i.Head, 0, 16), keys As Aes() = Nothing
        If Not _keys.TryGetValue(salt, keys) Then
            Dim bytes = i.Head.AsSpan(0, 16).ToArray()
            keys = {Rfc2898DeriveBytes.Pbkdf2(secret, bytes, 100001, HashAlgorithmName.SHA256, 32), Rfc2898DeriveBytes.Pbkdf2(secret, bytes, 1024, HashAlgorithmName.SHA1, 32)}.
                Select(Function(k)
                           Dim a = Aes.Create()
                           a.Key = k
                           CryptographicOperations.ZeroMemory(k)
                           Return a
                       End Function).ToArray()
            _keys(salt) = keys
        End If
        For Each a In keys
            Dim check = i.Head.AsSpan(32, 4).ToArray()
            Crypt(a, i.Start, 0, check, 0, 4)
            Dim known = check.AsSpan().SequenceEqual(KnownCheck)
            Dim kind = FileKind.Look(Piece(i, a, 0, 4096), Function() Piece(i, a, Math.Max(0, i.Size - 65536), 65536))
            If i.Aes Is Nothing OrElse known OrElse kind.Bits > i.Kind.Bits Then
                i.Aes = a
                i.Kind = kind
                i.Known = known
            End If
            If known Then Return
        Next
    End Sub

    Private Shared Function Piece(i As Item, a As Aes, offset As Long, count As Integer) As Byte()
        Dim b(CInt(Math.Min(count, i.Size - offset)) - 1) As Byte
        If b.Length = 0 Then Return b
        Using fs As New FileStream(i.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1)
            fs.Position = HeaderSize + offset
            fs.ReadExactly(b, 0, b.Length)
        End Using
        Crypt(a, i.Start, offset, b, 0, b.Length)
        Return b
    End Function

    ''' <summary>AES-CTR in place: encrypts the counter values and mixes them with the data.</summary>
    Private Shared Sub Crypt(a As Aes, start As Byte(), offset As Long, data As Byte(), at As Integer, count As Integer)
        If count = 0 Then Return
        Dim skip = CInt(offset And 15), blocks = (skip + count + 15) \ 16
        Dim pad(blocks * 16 - 1) As Byte, counter = CType(start.Clone(), Byte())
        ' counter = start + offset \ 16, as one 128-bit number
        Dim carry = CULng(offset >> 4)
        For i = 15 To 0 Step -1
            If carry = 0 Then Exit For
            Dim sum = CULng(counter(i)) + (carry And &HFFUL)
            counter(i) = CByte(sum And &HFFUL)
            carry = (carry >> 8) + (sum >> 8)
        Next
        For b = 0 To blocks - 1
            Buffer.BlockCopy(counter, 0, pad, b * 16, 16)
            For i = 15 To 0 Step -1
                If counter(i) <> 255 Then
                    counter(i) += CByte(1)
                    Exit For
                End If
                counter(i) = 0
            Next
        Next
        pad = a.EncryptEcb(pad, PaddingMode.None)
        For i = 0 To count - 1
            data(at + i) = data(at + i) Xor pad(skip + i)
        Next
    End Sub

    ' ---------- names ----------

    Private Shared ReadOnly BadLetters As Char() = "\/:*?""<>|".ToCharArray()

    ''' <summary>The real name (older folders), or Nothing.</summary>
    Private Shared Function RealName(raw As String, container As Item) As String
        If container Is Nothing Then Return Nothing
        Dim b = DecodeName(raw)
        If b Is Nothing Then Return Nothing
        Crypt(container.Aes, container.Start, 0, b, 0, b.Length)
        Try
            Dim name = New UTF8Encoding(False, True).GetString(b)
            If name.Trim() = "" OrElse name = "." OrElse name = ".." OrElse name.Any(Function(c) c < " "c) Then Return Nothing
            ' names that a phone allows and Windows does not
            For Each c In BadLetters
                name = name.Replace(c, "_"c)
            Next
            Return If(name.EndsWith("."c) OrElse name.EndsWith(" "c), name.TrimEnd("."c, " "c) & "_", name)
        Catch ex As DecoderFallbackException
            Return Nothing
        End Try
    End Function

    Private Sub Fill(dir As DirectoryInfo, target As VaultNode, all As Dictionary(Of String, Item), container As Item)
        Dim counts As New Dictionary(Of String, Integer)
        Dim numbered = Function(word As String, ending As String) As String
                           Dim i = counts.GetValueOrDefault(word) + 1
                           While target.Children.ContainsKey(word & " " & i & ending)
                               i += 1
                           End While
                           counts(word) = i
                           _NamesKnown = False
                           Return word & " " & i & ending
                       End Function
        For Each d In dir.EnumerateDirectories().Where(Function(x) x.LinkTarget Is Nothing).OrderBy(Function(x) x.CreationTimeUtc).ThenBy(Function(x) x.Name, StringComparer.Ordinal)
            Dim name = RealName(d.Name, container)
            Dim n = NewFolder(If(name Is Nothing OrElse target.Children.ContainsKey(name), numbered(Tr("Folder"), ""), name))
            Add(n, target, d)
            Fill(d, n, all, container)
        Next
        ' oldest first, so that new names follow the order of the dates
        For Each f In dir.EnumerateFiles().OrderBy(Function(x) x.LastWriteTimeUtc).ThenBy(Function(x) x.Name, StringComparer.Ordinal)
            Dim i As Item = Nothing
            If Not all.TryGetValue(f.FullName, i) Then Continue For
            Dim name = RealName(f.Name, container)
            If i.Size = 0 AndAlso (name = ".key" OrElse (name Is Nothing AndAlso DecodeName(f.Name).Length = 20)) Then Continue For
            Dim n As New VaultNode With {.Id = Guid.NewGuid(), .Size = i.Size, .Valid = i.Size, .Attributes = ReadOnlyFile,
                                         .Name = If(name Is Nothing OrElse target.Children.ContainsKey(name), numbered(i.Kind.Word, i.Kind.Ending), name)}
            Add(n, target, f)
            _items(n) = i
        Next
        target.Modified = dir.LastWriteTimeUtc.ToFileTimeUtc()
    End Sub

    Private Shared Sub Add(n As VaultNode, parent As VaultNode, info As FileSystemInfo)
        n.Parent = parent
        n.Created = info.CreationTimeUtc.ToFileTimeUtc()
        n.Modified = info.LastWriteTimeUtc.ToFileTimeUtc()
        n.Accessed = n.Modified
        parent.Children(n.Name) = n
    End Sub

    ' ---------- reading ----------

    Private Sub Begin()
        ObjectDisposedException.ThrowIf(_disposed, Me)
        LastUsed = DateTime.UtcNow
    End Sub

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
            _open.Remove(n)
            CloseStream(n)
        End SyncLock
    End Sub

    Private Sub CloseStream(n As VaultNode)
        Dim i As Item = Nothing
        If Not _items.TryGetValue(n, i) Then Return
        i.Stream?.Dispose()
        i.Stream = Nothing
    End Sub

    Public Overrides Function Read(n As VaultNode, offset As Long, buffer As Byte(), start As Integer, count As Integer) As Integer
        SyncLock _lock
            Begin()
            If offset < 0 Then Throw New ArgumentOutOfRangeException(NameOf(offset))
            If offset >= n.Size Then Return 0
            count = CInt(Math.Min(count, n.Size - offset))
            Dim i = _items(n)
            If i.Stream Is Nothing Then i.Stream = New FileStream(i.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1)
            i.Stream.Position = HeaderSize + offset
            i.Stream.ReadExactly(buffer, start, count)
            Crypt(i.Aes, i.Start, offset, buffer, start, count)
            If n.Handles_ = 0 Then CloseStream(n)
            Return count
        End SyncLock
    End Function

    Public Overrides Sub Dispose()
        SyncLock _lock
            If _disposed Then Return
            _disposed = True
            For Each n In _items.Keys
                CloseStream(n)
            Next
            _open.Clear()
            For Each a In _keys.Values.SelectMany(Function(k) k)
                a.Dispose()
            Next
        End SyncLock
    End Sub
End Class
