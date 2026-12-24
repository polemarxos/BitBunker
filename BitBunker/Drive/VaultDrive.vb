Option Strict On

Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Security.AccessControl
Imports System.Security.Cryptography
Imports System.Security.Principal
Imports System.Threading
Imports Fsp
Imports VolumeInfo = Fsp.Interop.VolumeInfo
Imports FileInfo = Fsp.Interop.FileInfo

''' <summary>Shows an open vault as a drive letter through WinFsp. Files are decrypted in memory only.</summary>
Public NotInheritable Class VaultDrive
    Inherits FileSystemBase

    Private Const CreateDirectoryOption As UInteger = 1
    Private Const NoAttributes As UInteger = &HFFFFFFFFUI
    Private Const DirectoryAttribute As UInteger = &H10UI
    Private Const CrcError As Integer = &HC000003F

    Private ReadOnly _store As VaultStore
    Private ReadOnly _security As Byte()
    Private ReadOnly _created As ULong = CULng(DateTime.UtcNow.ToFileTimeUtc())
    Private _label As String

    Public Sub New(store As VaultStore, label As String)
        _store = store
        _label = If(label.Length > 32, label.Substring(0, 32), label)
        ' only this Windows user, administrators and Windows itself may look into the drive
        Dim me_ = WindowsIdentity.GetCurrent().User.Value
        Dim sd As New RawSecurityDescriptor($"O:{me_}G:{me_}D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;{me_})")
        ReDim _security(sd.BinaryLength - 1)
        sd.GetBinaryForm(_security, 0)
    End Sub

    Public Overrides Function ExceptionHandler(ex As Exception) As Integer
        Select Case True
            Case TypeOf ex Is CryptographicException
                Log.Write("Drive: unreadable data", ex)
                Return CrcError
            Case TypeOf ex Is UnauthorizedAccessException : Return STATUS_MEDIA_WRITE_PROTECTED
            Case TypeOf ex Is DirectoryNotFoundException : Return STATUS_OBJECT_PATH_NOT_FOUND
            Case TypeOf ex Is FileNotFoundException : Return STATUS_OBJECT_NAME_NOT_FOUND
            Case TypeOf ex Is ArgumentException : Return STATUS_OBJECT_NAME_INVALID
            Case TypeOf ex Is ObjectDisposedException : Return STATUS_DEVICE_NOT_READY
            Case TypeOf ex Is IOException
                Log.Write("Drive: disk error", ex)
                Dim code = ex.HResult And &HFFFF
                If (ex.HResult And &HFFFF0000) = &H80070000 AndAlso code <> 0 Then Return NtStatusFromWin32(CUInt(code))
                Return STATUS_IO_DEVICE_ERROR
        End Select
        Log.Write("Drive: unexpected error", ex, True)
        Return STATUS_UNEXPECTED_IO_ERROR
    End Function

    Public Overrides Function Init(host0 As Object) As Integer
        Dim host = DirectCast(host0, FileSystemHost)
        host.SectorSize = 4096
        host.SectorsPerAllocationUnit = 1
        host.MaxComponentLength = 255
        host.FileInfoTimeout = 1000
        host.CaseSensitiveSearch = False
        host.CasePreservedNames = True
        host.UnicodeOnDisk = True
        host.PersistentAcls = False
        host.PostCleanupWhenModifiedOnly = True
        host.PassQueryDirectoryPattern = False
        host.FlushAndPurgeOnCleanup = True
        host.VolumeCreationTime = _created
        host.VolumeSerialNumber = CUInt(BitConverter.ToUInt32(SHA256.HashData(Text.Encoding.UTF8.GetBytes(_store.Folder.ToUpperInvariant())), 0))
        host.FileSystemName = "NTFS"
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function GetVolumeInfo(ByRef volume As VolumeInfo) As Integer
        volume = Nothing
        Try
            Dim d As New DriveInfo(Path.GetPathRoot(_store.Folder))
            volume.TotalSize = CULng(d.TotalSize)
            volume.FreeSize = CULng(d.AvailableFreeSpace)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is UnauthorizedAccessException
            ' a vault on a network path has no drive letter of its own
            volume.TotalSize = 1UL << 40
            volume.FreeSize = 1UL << 39
        End Try
        volume.SetVolumeLabel(_label)
        Return STATUS_SUCCESS
    End Function

    Private Shared Function Fill(n As VaultNode) As FileInfo
        Dim i As FileInfo = Nothing
        i.FileAttributes = n.Attributes
        i.FileSize = CULng(n.Size)
        i.AllocationSize = ((CULng(n.Size) + 4095UL) \ 4096UL) * 4096UL
        i.CreationTime = CULng(n.Created)
        i.LastAccessTime = CULng(n.Accessed)
        i.LastWriteTime = CULng(n.Modified)
        i.ChangeTime = i.LastWriteTime
        i.IndexNumber = BitConverter.ToUInt64(n.Id.ToByteArray(), 0)
        Return i
    End Function

    Private Function Missing(path_ As String) As Integer
        Dim parent = "", name = ""
        VaultStore.Split(path_, parent, name)
        Dim p = _store.Find(parent)
        Return If(p Is Nothing OrElse Not p.IsFolder, STATUS_OBJECT_PATH_NOT_FOUND, STATUS_OBJECT_NAME_NOT_FOUND)
    End Function

    Public Overrides Function GetSecurityByName(name As String, ByRef attributes As UInteger, ByRef security As Byte()) As Integer
        Dim n = _store.Find(name)
        If n Is Nothing Then Return Missing(name)
        attributes = n.Attributes
        If security IsNot Nothing Then security = _security
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function GetSecurity(node As Object, desc As Object, ByRef security As Byte()) As Integer
        security = _security
        Return STATUS_SUCCESS
    End Function

    ''' <summary>Permissions are the same everywhere in the drive; pretend success so programs that copy them carry on.</summary>
    Public Overrides Function SetSecurity(node As Object, desc As Object, sections As AccessControlSections, security As Byte()) As Integer
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function Create(name As String, options As UInteger, access As UInteger, attributes As UInteger, security As Byte(), allocation As ULong,
                                     ByRef node As Object, ByRef desc As Object, ByRef info As FileInfo, ByRef normalized As String) As Integer
        node = Nothing : desc = Nothing : normalized = Nothing : info = Nothing
        If _store.Find(name) IsNot Nothing Then Return STATUS_OBJECT_NAME_COLLISION
        If name.Contains(":"c) Then Return STATUS_OBJECT_NAME_INVALID
        Dim n = _store.CreateNode(name, (options And CreateDirectoryOption) <> 0, attributes And Not &H80UI)
        _store.OpenNode(n)
        node = n
        info = Fill(n)
        normalized = n.FullPath
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function Open(name As String, options As UInteger, access As UInteger, ByRef node As Object, ByRef desc As Object,
                                   ByRef info As FileInfo, ByRef normalized As String) As Integer
        node = Nothing : desc = Nothing : normalized = Nothing : info = Nothing
        Dim n = _store.Find(name)
        If n Is Nothing Then Return Missing(name)
        _store.OpenNode(n)
        node = n
        info = Fill(n)
        normalized = n.FullPath
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function Overwrite(node As Object, desc As Object, attributes As UInteger, replaceAttributes As Boolean, allocation As ULong, ByRef info As FileInfo) As Integer
        Dim n = DirectCast(node, VaultNode)
        _store.SetSize(n, 0)
        _store.SetInfo(n, If(replaceAttributes, attributes, attributes Or n.Attributes) Or &H20UI, Nothing, DateTime.UtcNow.ToFileTimeUtc())
        info = Fill(n)
        Return STATUS_SUCCESS
    End Function

    Public Overrides Sub Cleanup(node As Object, desc As Object, name As String, flags As UInteger)
        If (flags And CleanupDelete) = 0 Then Return
        Try
            _store.Delete(DirectCast(node, VaultNode))
        Catch ex As Exception
            Log.Write("Drive: could not delete", ex)
        End Try
    End Sub

    Public Overrides Sub Close(node As Object, desc As Object)
        Try
            _store.CloseNode(DirectCast(node, VaultNode))
        Catch ex As Exception
            Log.Write("Drive: could not save a file while closing it", ex)
        End Try
    End Sub

    Public Overrides Function Read(node As Object, desc As Object, buffer As IntPtr, offset As ULong, length As UInteger, ByRef transferred As UInteger) As Integer
        transferred = 0
        Dim n = DirectCast(node, VaultNode)
        If offset >= CULng(n.Size) Then Return STATUS_END_OF_FILE
        Dim pool = Buffers.ArrayPool(Of Byte).Shared.Rent(CInt(length))
        Try
            Dim got = _store.Read(n, CLng(offset), pool, 0, CInt(length))
            If got = 0 Then Return STATUS_END_OF_FILE
            Marshal.Copy(pool, 0, buffer, got)
            transferred = CUInt(got)
        Finally
            Buffers.ArrayPool(Of Byte).Shared.Return(pool, clearArray:=True)
        End Try
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function Write(node As Object, desc As Object, buffer As IntPtr, offset As ULong, length As UInteger, toEnd As Boolean, constrained As Boolean,
                                    ByRef transferred As UInteger, ByRef info As FileInfo) As Integer
        transferred = 0
        Dim n = DirectCast(node, VaultNode)
        If constrained Then
            If offset >= CULng(n.Size) Then
                info = Fill(n)
                Return STATUS_SUCCESS
            End If
            length = CUInt(Math.Min(CULng(length), CULng(n.Size) - offset))
        End If
        Dim pool = Buffers.ArrayPool(Of Byte).Shared.Rent(CInt(length))
        Try
            Marshal.Copy(buffer, pool, 0, CInt(length))
            ' the end of the file is looked up under the store's own lock
            If toEnd Then _store.Append(n, pool, 0, CInt(length)) Else _store.Write(n, CLng(offset), pool, 0, CInt(length))
            transferred = length
        Finally
            Buffers.ArrayPool(Of Byte).Shared.Return(pool, clearArray:=True)
        End Try
        info = Fill(n)
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function Flush(node As Object, desc As Object, ByRef info As FileInfo) As Integer
        info = Nothing
        If node Is Nothing Then
            _store.Sync()
        Else
            Dim n = DirectCast(node, VaultNode)
            _store.Flush(n)
            info = Fill(n)
        End If
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function GetFileInfo(node As Object, desc As Object, ByRef info As FileInfo) As Integer
        info = Fill(DirectCast(node, VaultNode))
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function SetBasicInfo(node As Object, desc As Object, attributes As UInteger, created As ULong, accessed As ULong, modified As ULong, changed As ULong, ByRef info As FileInfo) As Integer
        Dim n = DirectCast(node, VaultNode)
        _store.SetInfo(n, If(attributes = NoAttributes, CType(Nothing, UInteger?), attributes), If(created = 0, CType(Nothing, Long?), CLng(created)),
                       If(modified = 0, CType(Nothing, Long?), CLng(modified)), If(accessed = 0, CType(Nothing, Long?), CLng(accessed)))
        info = Fill(n)
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function SetFileSize(node As Object, desc As Object, size As ULong, isAllocation As Boolean, ByRef info As FileInfo) As Integer
        Dim n = DirectCast(node, VaultNode)
        ' a larger allocation is only a hint; a smaller one cuts the file
        If Not isAllocation OrElse size < CULng(n.Size) Then _store.SetSize(n, CLng(size))
        info = Fill(n)
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function CanDelete(node As Object, desc As Object, name As String) As Integer
        Dim n = DirectCast(node, VaultNode)
        If _store.IsReadOnly Then Return STATUS_MEDIA_WRITE_PROTECTED
        If n.IsFolder AndAlso _store.List(n).Length > 0 Then Return STATUS_DIRECTORY_NOT_EMPTY
        Return STATUS_SUCCESS
    End Function

    Public Overrides Function Rename(node As Object, desc As Object, oldName As String, newName As String, replace As Boolean) As Integer
        Dim n = DirectCast(node, VaultNode)
        Dim there = _store.Find(newName)
        If there IsNot Nothing AndAlso there IsNot n Then
            If Not replace Then Return STATUS_OBJECT_NAME_COLLISION
            If there.IsFolder Then Return STATUS_ACCESS_DENIED
        End If
        _store.Rename(n, newName, replace)
        Return STATUS_SUCCESS
    End Function

    Private Class Listing
        Public Items As KeyValuePair(Of String, VaultNode)()
        Public Position As Integer
    End Class

    Public Overrides Function ReadDirectoryEntry(node As Object, desc As Object, pattern As String, marker As String, ByRef context As Object, ByRef name As String, ByRef info As FileInfo) As Boolean
        Dim list = TryCast(context, Listing)
        If list Is Nothing Then
            Dim folder = DirectCast(node, VaultNode)
            Dim items As New List(Of KeyValuePair(Of String, VaultNode))
            If folder.Parent IsNot Nothing Then
                items.Add(KeyValuePair.Create(".", folder))
                items.Add(KeyValuePair.Create("..", folder.Parent))
            End If
            For Each n In _store.List(folder)
                items.Add(KeyValuePair.Create(n.Name, n))
            Next
            list = New Listing With {.Items = items.ToArray()}
            If marker = "." Then
                list.Position = 1
            ElseIf marker = ".." Then
                list.Position = 2
            ElseIf marker IsNot Nothing Then
                ' same order as the store: continue after the marker even if that file is gone by now
                While list.Position < list.Items.Length AndAlso (list.Items(list.Position).Key = "." OrElse list.Items(list.Position).Key = ".." OrElse
                      StringComparer.OrdinalIgnoreCase.Compare(list.Items(list.Position).Key, marker) <= 0)
                    list.Position += 1
                End While
            End If
            context = list
        End If
        If list.Position >= list.Items.Length Then
            name = Nothing
            info = Nothing
            Return False
        End If
        Dim item = list.Items(list.Position)
        list.Position += 1
        name = item.Key
        info = Fill(item.Value)
        Return True
    End Function
End Class
