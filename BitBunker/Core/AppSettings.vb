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
    ''' <summary>The .sec Viewer's list.</summary>
    Public Property SecFolders As New List(Of KnownVault)

    Private Shared _current As AppSettings
    ''' <summary>The tests and the screenshots use their own folder.</summary>
    Public Shared Property DataFolder As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BitBunker")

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
