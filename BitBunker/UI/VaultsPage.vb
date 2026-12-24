Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>The list of encrypted vaults: make, open as a drive or in the app, lock.</summary>
Public Class VaultsPage
    Inherits Page

    Private ReadOnly _driver As New Card()
    Private ReadOnly _driverText As New TextLine("")
    Private ReadOnly _install As New FlatButton(Tr("Install the driver"), Look.Primary)
    Private ReadOnly _list As New Stack() With {.Gap = Px(12)}
    Private ReadOnly _notice As New Card()
    Private ReadOnly _noticeText As New TextLine("")
    Private _ready As Boolean
    Private _installing As Boolean
    ''' <summary>For the screenshots: pretend the driver is there or not.</summary>
    Friend Shared Property ReadyOverride As Boolean?

    Public Sub New()
        MyBase.New(Tr("Hidden drives"), Tr("Encrypted vaults that open as a drive, like V:, or right here in the app."))
        Dim make_ As New FlatButton(Tr("New vault"), Look.Primary, "plus"), add_ As New FlatButton(Tr("Add an existing one"), Look.Normal, "folder")
        _driver.AddAll(New TextLine(Tr("For a drive letter Windows needs a free driver"), Theme.Bold), _driverText, New Row(Nothing, _install))
        _notice.AddAll(_noticeText)
        Content.AddAll(New Row(Nothing, make_, add_), _notice, _driver, _list)
        Content.Show_(_notice, False)
        AddHandler make_.Click, Sub() MakeVault()
        AddHandler add_.Click, Sub()
                                   Dim p = Shell.PickFolder(FindForm(), Tr("Choose the vault's folder"))
                                   If p <> "" Then AddExisting(p)
                               End Sub
        AddHandler _install.Click, Sub() InstallDriver()
        AddHandler Session.Changed, AddressOf Rebuild
        AddHandler Disposed, Sub() RemoveHandler Session.Changed, AddressOf Rebuild
        Entered()
    End Sub

    Public Overrides Sub Entered()
        _ready = If(ReadyOverride, DriveSupport.IsReady())
        ShowDriver("")
        Rebuild()
    End Sub

    Private Sub ShowDriver(status As String)
        If status = "" Then status = Tr("WinFsp, open source. It is downloaded once into the ""tools"" folder of the app and installed by Windows, which asks for permission. Without it everything else works, and vaults open here in the app.")
        _driverText.Say(status)
        Content.Show_(_driver, Not _ready)
    End Sub

    Private Sub Notice(text_ As String, Optional color_ As Color = Nothing)
        Content.Show_(_notice, text_ <> "")
        _notice.Tint = color_
        _noticeText.Say(text_, color_)
        _notice.Invalidate()
        Arrange()
    End Sub

    Private Async Sub InstallDriver()
        If _installing Then Return
        _installing = True
        _install.Enabled = False
        Try
            Dim progress As New Progress(Of Integer)(Sub(p) If _installing Then ShowDriver(Tr("Downloading... {0}%", p)))
            Await DriveSupport.InstallAsync(progress, CancellationToken.None)
            _installing = False
            Entered()
            If _ready Then Notice(Tr("The driver is installed. Vaults now open as a drive."), Theme.Good) Else ShowDriver(Tr("Windows says it is finished, but the driver was not found. Restart the PC and look here again."))
        Catch ex As Exception When TypeOf ex Is OperationCanceledException OrElse (TypeOf ex Is System.ComponentModel.Win32Exception AndAlso DirectCast(ex, System.ComponentModel.Win32Exception).NativeErrorCode = 1223)
            _installing = False
            ShowDriver(Tr("The installation was cancelled."))
        Catch ex As Exception
            _installing = False
            Log.Write("Driver installation failed", ex)
            ShowDriver(Tr("The driver could not be installed: {0}", ex.Message))
        Finally
            _install.Enabled = True
        End Try
    End Sub

    ' ---------- the list ----------

    Private Sub Rebuild()
        If IsDisposed Then Return
        Dim place = AutoScrollPosition
        SuspendLayout()
        Dim old = _list.Controls.Cast(Of Control)().ToArray()
        _list.Controls.Clear()
        For Each c In old
            c.Dispose()
        Next
        For Each known In AppSettings.Current.Vaults
            _list.AddAll(MakeCard(known))
        Next
        If AppSettings.Current.Vaults.Count = 0 Then
            _list.AddAll(New Card(New TextLine(Tr("No vaults yet"), Theme.Section),
                                  New TextLine(Tr("A vault is a folder with encrypted files. When you open it with the password, you see your files as usual; when you lock it, only unreadable data is left."), Nothing, True)))
        End If
        ResumeLayout()
        Arrange()
        AutoScrollPosition = New Point(-place.X, -place.Y)
    End Sub

    Private Function MakeCard(known As KnownVault) As Card
        Dim m = Session.Find(known.Folder), exists = VaultStore.IsVault(known.Folder)
        Dim head As New TextLine(Path.GetFileName(known.Folder), Theme.Section) With {.OneLine = True}
        Dim state As New TextLine("", Theme.Bold)
        Dim buttons As New Row(Nothing)
        Dim more As New FlatButton("", Look.Quiet, "more") With {.AccessibleName = Tr("More")}
        AddHandler more.Click, Sub() ShowMenu(more, known)
        If m IsNot Nothing Then
            Dim text_ = If(m.IsDrive, Tr("Open as drive {0}", m.Letter & ":"), Tr("Open in the app"))
            If m.Store.IsReadOnly Then text_ &= " · " & Tr("read-only")
            state.Say(text_, Theme.Good)
            If m.IsDrive Then
                Dim go As New FlatButton(Tr("Open {0}", m.Letter & ":"), Look.Normal, "drive")
                AddHandler go.Click, Sub() Shell.OpenFolder(m.Letter & ":\")
                buttons.Controls.Add(go)
            End If
            Dim look_ As New FlatButton(Tr("Show files"), Look.Normal, "folder"), lock_ As New FlatButton(Tr("Lock"), Look.Primary, "lock")
            AddHandler look_.Click, Sub() Session.Browse(FindForm(), known.Folder)
            AddHandler lock_.Click, Sub() Session.LockVault(FindForm(), known.Folder, ask:=True)
            buttons.Controls.Add(look_)
            buttons.Controls.Add(lock_)
        ElseIf exists Then
            state.Say(Tr("Locked"), Theme.Muted)
            Dim open_ As New FlatButton(Tr("Open"), Look.Primary, "unlock")
            AddHandler open_.Click, Sub() OpenVault(known, _ready, False)
            If _ready Then
                Dim letters As New Picker(Function() LetterChoices(), known.Letter, 170) With {.AccessibleName = Tr("Drive letter")}
                AddHandler letters.Changed, Sub()
                                                known.Letter = letters.Value
                                                AppSettings.Current.Save()
                                            End Sub
                buttons.Controls.Add(letters)
            End If
            buttons.Controls.Add(open_)
        Else
            state.Say(Tr("Not found. Is the disk connected?"), Theme.Warn)
        End If
        Return New Card(New Row(head, head, more), state, New TextLine(known.Folder, Theme.Small, True) With {.OneLine = True}, Stack.Spaced(buttons, 6)) With {.Gap = Px(4)}
    End Function

    Private Shared Function LetterChoices() As List(Of KeyValuePair(Of String, String))
        Dim result As New List(Of KeyValuePair(Of String, String)) From {KeyValuePair.Create("", Tr("Any letter"))}
        result.AddRange(MountedVault.FreeLetters().OrderBy(Function(l) l).Select(Function(l) KeyValuePair.Create(l, Tr("Drive {0}", l & ":"))))
        Return result
    End Function

    Private Sub ShowMenu(at As Control, known As KnownVault)
        Dim menu = Menus.Make(), m = Session.Find(known.Folder), exists = VaultStore.IsVault(known.Folder)
        If m Is Nothing AndAlso exists Then
            If _ready Then Menus.Add(menu, Tr("Open only in the app"), Sub() OpenVault(known, False, False))
            Menus.Add(menu, Tr("Open read-only"), Sub() OpenVault(known, _ready, True))
            Menus.Add(menu, Tr("Change password..."), Sub() ChangePassword(known))
        End If
        If exists Then Menus.Add(menu, Tr("Show the encrypted folder"), Sub() Shell.Reveal(known.Folder))
        If m Is Nothing Then
            Menus.Add(menu, Tr("Remove from this list"), Sub()
                                                             AppSettings.Current.Vaults.Remove(known)
                                                             AppSettings.Current.Save()
                                                             Notice(Tr("Removed from the list only. The encrypted folder is still at {0}", known.Folder))
                                                             Rebuild()
                                                         End Sub)
        End If
        menu.Show(at, New Point(0, at.Height))
    End Sub

    ' ---------- actions ----------

    Friend Sub MakeVault()
        Dim parent_ = Shell.PickFolder(FindForm(), Tr("Choose an empty folder for the new vault, or make one"))
        If parent_ = "" Then Return
        Dim target = parent_
        If Directory.EnumerateFileSystemEntries(parent_).Any() OrElse Path.GetDirectoryName(Path.GetFullPath(parent_)) Is Nothing Then target = Shell.FreePath(Path.Combine(parent_, "BitBunker"))
        Dim text_ = Tr("It will be made here: {0}", target) & vbLf & Tr("It starts empty. After you open it, copy your files in and then delete the originals yourself.")
        Using d As New NewPasswordDialog(Tr("New vault"), text_, Tr("Make the vault"), False, Sub(old, pw) VaultStore.Create(target, pw))
            If d.ShowDialog(FindForm()) <> DialogResult.OK Then Return
        End Using
        AppSettings.Current.Remember(target)
        Notice(Tr("The vault is ready. Open it to put files in."), Theme.Good)
        Rebuild()
    End Sub

    Friend Sub AddExisting(folder As String)
        If Not VaultStore.IsVault(folder) Then
            Notice(Tr("There is no BitBunker vault in this folder: {0}", folder), Theme.Danger)
            Return
        End If
        AppSettings.Current.Remember(folder)
        Notice("")
        Rebuild()
    End Sub

    Private Sub ChangePassword(known As KnownVault)
        Using d As New NewPasswordDialog(Tr("Change password"), Path.GetFileName(known.Folder), Tr("Change password"), True, Sub(old, pw) VaultStore.ChangePassword(known.Folder, old, pw))
            If d.ShowDialog(FindForm()) = DialogResult.OK Then Notice(Tr("The password was changed."), Theme.Good)
        End Using
    End Sub

    Private Sub OpenVault(known As KnownVault, asDrive As Boolean, readOnly_ As Boolean)
        Notice("")
        Dim opened As MountedVault = Nothing, driveProblem = ""
        Using d As New PasswordDialog(Tr("Open {0}", Path.GetFileName(known.Folder)), known.Folder, Tr("Open"),
            Sub(pw)
                Dim store = VaultStore.Open(known.Folder, pw, readOnly_)
                Try
                    If asDrive Then
                        Dim free = MountedVault.FreeLetters()
                        If free.Count = 0 Then Throw New IOException(Tr("There is no free drive letter."))
                        Try
                            opened = New MountedVault(store, If(free.Contains(known.Letter), known.Letter, free(0)))
                        Catch ex As Exception
                            Log.Write("Could not make the drive", ex)
                            driveProblem = ex.Message
                            opened = New MountedVault(store, "")
                        End Try
                    Else
                        opened = New MountedVault(store, "")
                    End If
                Catch
                    store.Dispose()
                    Throw
                End Try
            End Sub)
            If d.ShowDialog(FindForm()) <> DialogResult.OK Then Return
        End Using
        Session.Add(known.Folder, opened)
        If opened.Store.Damaged Then
            Notice(Tr("Part of this vault's file list is damaged, so it was opened read-only. Copy your files out to a safe place."), Theme.Warn)
        ElseIf driveProblem <> "" Then
            Notice(Tr("The drive could not be made, so the vault is open here in the app. {0}", driveProblem), Theme.Warn)
        End If
        If opened.IsDrive Then Shell.OpenFolder(opened.Letter & ":\") Else Session.Browse(FindForm(), known.Folder)
    End Sub
End Class
