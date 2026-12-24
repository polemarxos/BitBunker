Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms

''' <summary>The vaults that are open right now. Used from the window's thread only (opening itself may run elsewhere).</summary>
Public Module Session

    Private ReadOnly _open As New Dictionary(Of String, MountedVault)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _browsers As New Dictionary(Of String, BrowseForm)(StringComparer.OrdinalIgnoreCase)
    Public Event Changed()

    Public ReadOnly Property Count As Integer
        Get
            Return _open.Count
        End Get
    End Property

    Public Function Find(folder As String) As MountedVault
        Dim m As MountedVault = Nothing
        Return If(_open.TryGetValue(folder, m), m, Nothing)
    End Function

    Public Sub Add(folder As String, m As MountedVault)
        _open(folder) = m
        Log.Write("Vault opened" & If(m.IsDrive, " as drive " & m.Letter & ":", " inside the app"))
        RaiseEvent Changed()
    End Sub

    Public Sub Browse(owner As Form, folder As String)
        Dim f As BrowseForm = Nothing
        If _browsers.TryGetValue(folder, f) Then
            If f.WindowState = FormWindowState.Minimized Then f.WindowState = FormWindowState.Normal
            f.Activate()
            Return
        End If
        f = New BrowseForm(Find(folder).Store)
        _browsers(folder) = f
        AddHandler f.FormClosed, Sub()
                                     _browsers.Remove(folder)
                                     f.Dispose()
                                 End Sub
        f.Show()
    End Sub

    Public Function IsBusy(folder As String) As Boolean
        Dim f As BrowseForm = Nothing
        Return _browsers.TryGetValue(folder, f) AndAlso f.IsBusy
    End Function

    ''' <summary>
    ''' Closes a vault and its drive. ask = question the user when files are open; without it a vault in use stays
    ''' open, unless force is set (the app or Windows is closing).
    ''' </summary>
    Public Function LockVault(owner As IWin32Window, folder As String, ask As Boolean, Optional force As Boolean = False) As Boolean
        Dim m = Find(folder)
        If m Is Nothing Then Return True
        If IsBusy(folder) AndAlso Not force Then
            If ask Then AskDialog.Tell(owner, Tr("Files are still being copied"), Tr("Wait for the copy to finish, or cancel it, and then lock the vault."))
            Return False
        End If
        If m.Store.OpenFiles > 0 AndAlso Not force Then
            If Not ask Then Return False
            If Not AskDialog.Ask(owner, Tr("Some files are still open"), Tr("Another program is using {0} files in this vault. Save your work there first; changes that are not saved yet would be lost.", m.Store.OpenFiles),
                                 Tr("Lock anyway"), Tr("Cancel"), danger:=True) Then Return False
        End If
        Dim f As BrowseForm = Nothing
        If _browsers.TryGetValue(folder, f) Then f.CloseNow()
        _open.Remove(folder)
        Try
            m.Dispose()
            Log.Write("Vault locked")
        Catch ex As Exception
            Log.Write("Problem while locking a vault", ex)
            If Not force Then AskDialog.Tell(owner, Tr("The vault is locked, but something went wrong"), ex.Message)
        End Try
        RaiseEvent Changed()
        Return True
    End Function

    ''' <summary>Returns how many vaults stayed open because they are in use.</summary>
    Public Function LockAll(owner As IWin32Window, ask As Boolean, Optional force As Boolean = False) As Integer
        For Each folder In _open.Keys.ToArray()
            LockVault(owner, folder, ask, force)
        Next
        Return _open.Count
    End Function

    Public Function AnyBusy() As Boolean
        Return _open.Keys.Any(Function(k) IsBusy(k))
    End Function

    Public Sub LockIdle(minutes As Integer)
        If minutes <= 0 Then Return
        For Each p In _open.ToArray()
            If (DateTime.UtcNow - p.Value.Store.LastUsed).TotalMinutes >= minutes Then LockVault(Nothing, p.Key, ask:=False)
        Next
    End Sub
End Module
