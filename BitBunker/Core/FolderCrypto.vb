Option Strict On
Option Explicit On

Imports System.Buffers.Binary
Imports System.Collections.Generic
Imports System.Formats.Tar
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading

''' <summary>What went into (or came out of) a .vault file.</summary>
Public Class VaultReport
    Public Property Files As Integer
    Public Property Folders As Integer
    Public Property Bytes As Long
    ''' <summary>Links and junctions: they point to other places, so they are left out.</summary>
    Public ReadOnly Property Skipped As New List(Of String)
End Class

''' <summary>
''' Locks a whole folder into one .vault file and back.
''' File: "FVLT" | version (1) | rounds (4) | salt (32) | pieces [length (4) | tag (16) | data]. The data is a tar
''' archive, so file names and sub-folders are hidden too.
''' </summary>
Public Module FolderCrypto

    Private Const SaltSize As Integer = 32
    Private Const HeaderSize As Integer = 9 + SaltSize
    Private Const AttributeKey As String = "BITBUNKER.attributes"
    Private ReadOnly Magic As Byte() = Encoding.ASCII.GetBytes("FVLT")

    ''' <summary>One file or folder found by Scan, with what is needed to notice later changes.</summary>
    Public Class ScanEntry
        Public Property FullPath As String
        Public Property Relative As String
        Public Property IsFolder As Boolean
        Public Property Size As Long
        Public Property Modified As DateTime
    End Class

    Public Class FolderScan
        Public ReadOnly Property Entries As New List(Of ScanEntry)
        Public ReadOnly Property Skipped As New List(Of String)
        Public Property Bytes As Long

        ''' <summary>True when both scans saw exactly the same files, sizes and times.</summary>
        Public Function SameAs(other As FolderScan) As Boolean
            If Entries.Count <> other.Entries.Count OrElse Skipped.Count <> other.Skipped.Count Then Return False
            For i = 0 To Entries.Count - 1
                Dim a = Entries(i), b = other.Entries(i)
                If a.Relative <> b.Relative OrElse a.IsFolder <> b.IsFolder Then Return False
                If Not a.IsFolder AndAlso (a.Size <> b.Size OrElse a.Modified <> b.Modified) Then Return False
            Next
            Return True
        End Function
    End Class

    ''' <summary>Everything inside a folder, parents before children. Links are not followed.</summary>
    Public Function Scan(folder As String, Optional token As CancellationToken = Nothing) As FolderScan
        Dim result As New FolderScan()
        ScanInto(result, New DirectoryInfo(folder), "", token)
        Return result
    End Function

    ''' <summary>About how large the .vault will be (never less than it really gets).</summary>
    Public Function Estimate(contents As FolderScan) As Long
        ' brackets on purpose: in VB "a \ b * c" means a \ (b * c)
        Dim tar = contents.Entries.Sum(Function(e) 2560L + ((e.Size + 511) \ 512) * 512 + ((e.Relative.Length * 6) \ 512) * 512) + 1024
        Return tar + ((tar \ ChunkFormat.ChunkSize) + 1) * 20 + HeaderSize
    End Function

    ''' <summary>A folder, or a single file as if it were alone in a folder.</summary>
    Public Function ScanAny(path_ As String, Optional token As CancellationToken = Nothing) As FolderScan
        If Not File.Exists(path_) Then Return Scan(path_, token)
        Dim info As New FileInfo(path_), result As New FolderScan() With {.Bytes = info.Length}
        result.Entries.Add(New ScanEntry With {.FullPath = info.FullName, .Relative = info.Name, .Size = info.Length, .Modified = info.LastWriteTimeUtc})
        Return result
    End Function

    Private Sub ScanInto(result As FolderScan, dir As DirectoryInfo, prefix As String, token As CancellationToken)
        For Each item In dir.EnumerateFileSystemInfos().OrderBy(Function(x) x.Name, StringComparer.Ordinal)
            token.ThrowIfCancellationRequested()
            Dim rel = prefix & item.Name
            If item.Attributes.HasFlag(FileAttributes.ReparsePoint) AndAlso item.LinkTarget IsNot Nothing Then
                result.Skipped.Add(rel)
                Continue For
            End If
            Dim subDir = TryCast(item, DirectoryInfo)
            If subDir IsNot Nothing Then
                result.Entries.Add(New ScanEntry With {.FullPath = item.FullName, .Relative = rel, .IsFolder = True, .Modified = item.LastWriteTimeUtc})
                ScanInto(result, subDir, rel & "/", token)
            Else
                Dim size = DirectCast(item, FileInfo).Length
                result.Entries.Add(New ScanEntry With {.FullPath = item.FullName, .Relative = rel, .Size = size, .Modified = item.LastWriteTimeUtc})
                result.Bytes += size
            End If
        Next
    End Sub

    ''' <summary>True when path is the folder itself or somewhere inside it.</summary>
    Public Function IsInside(path_ As String, folder As String) As Boolean
        Dim f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
        Dim p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path_))
        Return p.Equals(f, StringComparison.OrdinalIgnoreCase) OrElse
               p.StartsWith(If(Path.EndsInDirectorySeparator(f), f, f & Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>
    ''' Locks a folder, then reads the whole .vault back to be sure it opens. The original folder is not touched.
    ''' The vault only gets its final name after that check.
    ''' </summary>
    Public Function EncryptFolder(folder As String, vaultFile As String, password As String,
                                  Optional progress As IProgress(Of Long) = Nothing,
                                  Optional checking As IProgress(Of Long) = Nothing,
                                  Optional token As CancellationToken = Nothing,
                                  Optional contents As FolderScan = Nothing) As VaultReport
        RequirePassword(password)
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
        vaultFile = Path.GetFullPath(vaultFile)
        If Not Directory.Exists(folder) AndAlso Not (contents IsNot Nothing AndAlso File.Exists(folder)) Then Throw New DirectoryNotFoundException(Tr("The folder was not found: {0}", folder))
        If File.Exists(vaultFile) OrElse Directory.Exists(vaultFile) Then Throw New IOException(Tr("There is already a file with this name: {0}", vaultFile))
        If IsInside(vaultFile, folder) Then Throw New ArgumentException(Tr("The .vault file cannot be saved inside the folder you are locking."))
        If contents Is Nothing Then contents = Scan(folder, token)

        ' a new random salt every time = a new key, so no nonce is ever used twice with the same key
        Dim header(HeaderSize - 1) As Byte
        Magic.CopyTo(header, 0)
        header(4) = 1
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(5), Passwords.Iterations)
        Dim salt = RandomNumberGenerator.GetBytes(SaltSize)
        salt.CopyTo(header, 9)

        Dim report As New VaultReport()
        report.Skipped.AddRange(contents.Skipped)
        Dim temp = vaultFile & "." & Guid.NewGuid().ToString("N").Substring(0, 8) & ".part"
        Dim key = Passwords.DeriveKey(password, salt, Passwords.Iterations)
        Try
            Using output As New FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16)
                output.Write(header, 0, header.Length)
                Using aes As New AesGcm(key, ChunkFormat.TagSize), crypt As New EncryptStream(output, aes, header, progress, token)
                    Using tar As New TarWriter(crypt, TarEntryFormat.Pax, leaveOpen:=True)
                        For Each item In contents.Entries
                            token.ThrowIfCancellationRequested()
                            WriteEntry(tar, item, report)
                        Next
                    End Using
                    crypt.Finish()
                End Using
                output.Flush(flushToDisk:=True)
            End Using

            Dim seen = VerifyVault(temp, password, checking, token)
            If seen.Files <> report.Files OrElse seen.Folders <> report.Folders OrElse seen.Bytes <> report.Bytes Then
                Throw New InvalidDataException(Tr("The check after locking failed, so the vault was not kept. Your folder is untouched."))
            End If
            File.Move(temp, vaultFile)
        Finally
            CryptographicOperations.ZeroMemory(key)
            If File.Exists(temp) Then File.Delete(temp)
        End Try
        Return report
    End Function

    Private Sub WriteEntry(tar As TarWriter, item As ScanEntry, report As VaultReport)
        Dim attributes = File.GetAttributes(item.FullPath) And (FileAttributes.ReadOnly Or FileAttributes.Hidden Or FileAttributes.System Or FileAttributes.Archive)
        Dim extra As New Dictionary(Of String, String) From {{AttributeKey, CInt(attributes).ToString(Globalization.CultureInfo.InvariantCulture)}}
        If item.IsFolder Then
            tar.WriteEntry(New PaxTarEntry(TarEntryType.Directory, item.Relative & "/", extra) With {.ModificationTime = item.Modified})
            report.Folders += 1
            Return
        End If
        ' FileShare.Read: nobody can change the file while it is being copied
        Using data As New FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)
            tar.WriteEntry(New PaxTarEntry(TarEntryType.RegularFile, item.Relative, extra) With {.ModificationTime = item.Modified, .DataStream = data})
            report.Files += 1
            report.Bytes += data.Length
        End Using
    End Sub

    ''' <summary>Unlocks into a new folder. When anything goes wrong, no half-finished folder is left behind.</summary>
    Public Function DecryptFolder(vaultFile As String, targetFolder As String, password As String,
                                  Optional progress As IProgress(Of Long) = Nothing,
                                  Optional token As CancellationToken = Nothing) As VaultReport
        targetFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetFolder))
        If Directory.Exists(targetFolder) OrElse File.Exists(targetFolder) Then
            Throw New IOException(Tr("There is already a folder with this name: {0}", targetFolder))
        End If
        Dim temp = targetFolder & "." & Guid.NewGuid().ToString("N").Substring(0, 8) & ".part"
        Try
            Dim report = ReadVault(vaultFile, password, progress, token, temp)
            Directory.Move(temp, targetFolder)
            Return report
        Finally
            If Directory.Exists(temp) Then DeleteTree(temp)
        End Try
    End Function

    ''' <summary>Checks the password and every byte of the file, without writing anything to the disk.</summary>
    Public Function VerifyVault(vaultFile As String, password As String,
                                Optional progress As IProgress(Of Long) = Nothing,
                                Optional token As CancellationToken = Nothing) As VaultReport
        Return ReadVault(vaultFile, password, progress, token, Nothing)
    End Function

    Public Function LooksLikeVault(file_ As String) As Boolean
        Try
            Using fs As New FileStream(file_, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Dim head(4) As Byte
                Return fs.ReadAtLeast(head, 5, throwOnEndOfStream:=False) = 5 AndAlso head.AsSpan(0, 4).SequenceEqual(Magic) AndAlso head(4) = 1
            End Using
        Catch
            Return False
        End Try
    End Function

    ''' <summary>target Is Nothing = only check.</summary>
    Private Function ReadVault(vaultFile As String, password As String, progress As IProgress(Of Long),
                               token As CancellationToken, target As String) As VaultReport
        RequirePassword(password)
        Dim report As New VaultReport()
        Using input As New FileStream(vaultFile, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)
            Dim header(HeaderSize - 1) As Byte
            If input.ReadAtLeast(header, HeaderSize, throwOnEndOfStream:=False) < HeaderSize OrElse
               Not header.AsSpan(0, 4).SequenceEqual(Magic) OrElse header(4) <> 1 Then
                Throw New InvalidDataException(Tr("This is not a .vault file made by BitBunker."))
            End If
            Dim rounds = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(5))
            If rounds < Passwords.Iterations OrElse rounds > Passwords.MaxIterations Then Throw New InvalidDataException(Tr("This is not a .vault file made by BitBunker."))
            Dim key = Passwords.DeriveKey(password, header.AsSpan(9, SaltSize).ToArray(), rounds)
            Try
                Using aes As New AesGcm(key, ChunkFormat.TagSize), plain As New DecryptStream(input, aes, header, progress, token)
                    Dim isEmpty = plain.IsEmpty()        ' also finds a wrong password before any folder is made
                    If target IsNot Nothing Then Directory.CreateDirectory(target)
                    If Not isEmpty Then ReadEntries(plain, target, report, token)
                    plain.CopyTo(Stream.Null)            ' to the very end, so a cut file is noticed
                End Using
            Finally
                CryptographicOperations.ZeroMemory(key)
            End Try
        End Using
        Return report
    End Function

    Private Sub ReadEntries(plain As Stream, target As String, report As VaultReport, token As CancellationToken)
        Dim folders As New List(Of (Path As String, Time As DateTime, Attributes As FileAttributes))
        Using tar As New TarReader(plain, leaveOpen:=True)
            Dim entry = tar.GetNextEntry(copyData:=False)
            While entry IsNot Nothing
                token.ThrowIfCancellationRequested()
                Dim dest = If(target Is Nothing, Nothing, SafePath(target, entry.Name))
                Dim attributes = ReadAttributes(entry)
                If entry.EntryType = TarEntryType.Directory Then
                    report.Folders += 1
                    If dest IsNot Nothing Then
                        Directory.CreateDirectory(dest)
                        folders.Add((dest, entry.ModificationTime.UtcDateTime, attributes))
                    End If
                ElseIf entry.EntryType = TarEntryType.RegularFile Then
                    report.Files += 1
                    report.Bytes += entry.Length
                    If dest IsNot Nothing Then
                        Directory.CreateDirectory(Path.GetDirectoryName(dest))
                        Using fs As New FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16)
                            entry.DataStream?.CopyTo(fs)
                        End Using
                        File.SetLastWriteTimeUtc(dest, entry.ModificationTime.UtcDateTime)
                        SetAttributes(dest, attributes)
                    End If
                End If
                entry = tar.GetNextEntry(copyData:=False)
            End While
        End Using
        ' last, because adding files changes a folder's time
        For i = folders.Count - 1 To 0 Step -1
            Directory.SetLastWriteTimeUtc(folders(i).Path, folders(i).Time)
            SetAttributes(folders(i).Path, folders(i).Attributes)
        Next
    End Sub

    Private Function SafePath(target As String, name As String) As String
        Dim dest = Path.GetFullPath(Path.Combine(target, name.TrimEnd("/"c)))
        If Not IsInside(dest, target) OrElse dest.Equals(target, StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException(Tr("The file is damaged or incomplete."))
        End If
        Return dest
    End Function

    Private Function ReadAttributes(entry As TarEntry) As FileAttributes
        Dim pax = TryCast(entry, PaxTarEntry)
        Dim text As String = Nothing, value As Integer
        If pax IsNot Nothing AndAlso pax.ExtendedAttributes.TryGetValue(AttributeKey, text) AndAlso Integer.TryParse(text, value) Then
            Return CType(value, FileAttributes) And (FileAttributes.ReadOnly Or FileAttributes.Hidden Or FileAttributes.System Or FileAttributes.Archive)
        End If
        Return 0
    End Function

    Private Sub SetAttributes(path_ As String, attributes As FileAttributes)
        If Not OperatingSystem.IsWindows() OrElse attributes = 0 Then Return
        File.SetAttributes(path_, attributes Or (File.GetAttributes(path_) And FileAttributes.Directory))
    End Sub

    ''' <summary>Deletes a folder for good, read-only files included. Links are removed, never followed.</summary>
    Public Sub DeleteTree(folder As String)
        For Each item In New DirectoryInfo(folder).EnumerateFileSystemInfos().ToList()
            Dim isLink = item.Attributes.HasFlag(FileAttributes.ReparsePoint) AndAlso item.LinkTarget IsNot Nothing
            If item.Attributes.HasFlag(FileAttributes.ReadOnly) Then item.Attributes = item.Attributes And Not FileAttributes.ReadOnly
            If TypeOf item Is DirectoryInfo AndAlso Not isLink Then DeleteTree(item.FullName) Else item.Delete()
        Next
        Dim me_ = New DirectoryInfo(folder)
        If me_.Attributes.HasFlag(FileAttributes.ReadOnly) Then me_.Attributes = me_.Attributes And Not FileAttributes.ReadOnly
        me_.Delete()
    End Sub

    Private Sub RequirePassword(password As String)
        If String.IsNullOrEmpty(password) Then Throw New ArgumentException(Tr("Type a password."))
    End Sub
End Module
