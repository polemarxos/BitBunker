Option Strict On

Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text.Json

''' <summary>A vault the user added to the list. Passwords are never saved.</summary>
Public Class KnownVault
    Public Property Folder As String = ""
    Public Property Letter As String = ""
    Public Property [ReadOnly] As Boolean
End Class

Public Class AppSettings
    Public Property Language As String = ""
    ''' <summary>0 = like Windows, 1 = light, 2 = dark.</summary>
    Public Property Theme As Integer = 0
    ''' <summary>Lock a drive after this many minutes without use (0 = never).</summary>
    Public Property IdleMinutes As Integer = 0
    Public Property LockOnSleep As Boolean = True
    Public Property LockOnWinLock As Boolean = False
    ''' <summary>Locks everything from anywhere, e.g. "Ctrl+Alt+L"; "" = off.</summary>
    Public Property LockKey As String = "Ctrl+Alt+L"
    Public Property Vaults As New List(Of KnownVault)
    ''' <summary>The app window of a vault shows pictures instead of a list.</summary>
    Public Property Thumbnails As Boolean
    ''' <summary>Look for a new version when BitBunker starts.</summary>
    Public Property CheckUpdates As Boolean = True
    ''' <summary>The .sec Viewer's list.</summary>
    Public Property SecFolders As New List(Of KnownVault)

    Private Shared _current As AppSettings
    ''' <summary>The tests and the screenshots use their own folder.</summary>
    Public Shared Property DataFolder As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BitBunker")

    ''' <summary>This file next to BitBunker.exe makes it portable: settings and log in the "data" folder next to it.</summary>
    Public Shared ReadOnly Property PortableMarker As String = Path.Combine(AppContext.BaseDirectory, "BitBunker.portable")
    Public Shared ReadOnly Property PortableFolder As String = Path.Combine(AppContext.BaseDirectory, "data")
    Private Shared ReadOnly NormalFolder As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BitBunker")

    Public Shared ReadOnly Property IsPortable As Boolean
        Get
            Return File.Exists(PortableMarker)
        End Get
    End Property

    ''' <summary>Called first thing at start.</summary>
    Public Shared Sub ChooseFolder()
        DataFolder = If(IsPortable, PortableFolder, NormalFolder)
    End Sub

    ''' <summary>
    ''' Moves the settings and the log to the other place and leaves nothing in the old one. Throws when the app's folder
    ''' cannot be written to (for example an installation for all users).
    ''' </summary>
    Public Shared Sub SetPortable(portable As Boolean)
        If portable = IsPortable Then Return
        Dim target = If(portable, PortableFolder, NormalFolder), old = DataFolder
        Directory.CreateDirectory(target)
        Dim probe = Path.Combine(target, ".write-test")
        File.WriteAllText(probe, "")
        File.Delete(probe)
        For Each name In {"settings.json", "app.log", "app.log.old"}
            If File.Exists(Path.Combine(old, name)) Then File.Copy(Path.Combine(old, name), Path.Combine(target, name), overwrite:=True)
        Next
        If portable Then File.WriteAllText(PortableMarker, "BitBunker keeps its settings in the ""data"" folder next to it." & Environment.NewLine) Else File.Delete(PortableMarker)
        DataFolder = target
        Current.Save()
        For Each name In {"settings.json", "app.log", "app.log.old"}
            Try
                File.Delete(Path.Combine(old, name))
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
        Next
        Try
            If Not Directory.EnumerateFileSystemEntries(old).Any() Then Directory.Delete(old)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    Public Shared ReadOnly Property Current As AppSettings
        Get
            If _current Is Nothing Then _current = Load()
            Return _current
        End Get
    End Property

    Private Shared Function Load() As AppSettings
        Dim result As AppSettings = Nothing
        Try
            Dim f = Path.Combine(DataFolder, "settings.json")
            If File.Exists(f) Then result = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(f))
        Catch ex As Exception
            Log.Write("Could not read the settings, using the defaults", ex)
        End Try
        If result Is Nothing Then result = New AppSettings()
        If result.Vaults Is Nothing Then result.Vaults = New List(Of KnownVault)
        If result.SecFolders Is Nothing Then result.SecFolders = New List(Of KnownVault)
        For Each list In {result.Vaults, result.SecFolders}
            list.RemoveAll(Function(v) v Is Nothing OrElse String.IsNullOrWhiteSpace(v.Folder))
            For Each v In list
                If v.Letter Is Nothing Then v.Letter = ""
            Next
        Next
        ' portable on a USB disk: the disk may have another letter on this PC
        If IsPortable Then
            Dim here = Path.GetPathRoot(AppContext.BaseDirectory)
            For Each v In result.Vaults.Concat(result.SecFolders)
                Dim root = Path.GetPathRoot(v.Folder)
                If root <> "" AndAlso Not Directory.Exists(v.Folder) AndAlso root.Length = 3 AndAlso here.Length = 3 AndAlso
                   Directory.Exists(here & v.Folder.Substring(3)) Then v.Folder = here & v.Folder.Substring(3)
            Next
        End If
        ' .sec folders added to the vaults by a test build belong to the viewer
        Dim moved = result.Vaults.Where(Function(v) Not VaultStore.IsVault(v.Folder) AndAlso SecFolder.IsSecFolder(v.Folder)).ToList()
        For Each v In moved
            result.Vaults.Remove(v)
            If Not result.SecFolders.Any(Function(x) x.Folder.Equals(v.Folder, StringComparison.OrdinalIgnoreCase)) Then result.SecFolders.Add(v)
        Next
        Return result
    End Function

    Public Sub Save()
        Try
            Directory.CreateDirectory(DataFolder)
            Dim f = Path.Combine(DataFolder, "settings.json")
            File.WriteAllText(f & ".new", JsonSerializer.Serialize(Me, New JsonSerializerOptions With {.WriteIndented = True}))
            File.Move(f & ".new", f, overwrite:=True)
        Catch ex As Exception
            Log.Write("Could not save the settings", ex)
        End Try
    End Sub

    Public Function Remember(folder As String, Optional sec As Boolean = False) As KnownVault
        Dim full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
        Dim list = If(sec, SecFolders, Vaults)
        Dim known = list.FirstOrDefault(Function(v) v.Folder.Equals(full, StringComparison.OrdinalIgnoreCase))
        If known Is Nothing Then
            known = New KnownVault With {.Folder = full}
            list.Add(known)
            Save()
        End If
        Return known
    End Function
End Class
