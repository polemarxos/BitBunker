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
    Private ReadOnly _job As New JobCard()
    Private _checking As Boolean
    Private ReadOnly _noticeText As New TextLine("")
    Private _ready As Boolean
    Private _installing As Boolean
    ''' <summary>For the screenshots: pretend the driver is there or not.</summary>
    Friend Shared Property ReadyOverride As Boolean?
    ''' <summary>True = the .sec Viewer: phone folders, read-only.</summary>
    Private ReadOnly _sec As Boolean

    Public Sub New(Optional secViewer As Boolean = False)
        MyBase.New(If(secViewer, Tr(".sec Viewer"), Tr("Hidden drives")),
                   If(secViewer, Tr("Encrypted .sec folders from a phone. They open read-only, as a drive or here in the app, and can be copied into a vault."),
                      Tr("Encrypted vaults that open as a drive, like V:, or right here in the app.")))
        _sec = secViewer
        Dim add_ As New FlatButton(If(secViewer, Tr("Add a .sec folder"), Tr("Add an existing one")), If(secViewer, Look.Primary, Look.Normal), "folder")
        _driver.AddAll(New TextLine(Tr("For a drive letter Windows needs a free driver"), Theme.Bold), _driverText, New Row(Nothing, _install))
        _notice.AddAll(_noticeText)
        If secViewer Then
            Content.AddAll(New Row(Nothing, add_), _notice, _job, _driver, _list)
        Else
            Dim make_ As New FlatButton(Tr("New vault"), Look.Primary, "plus")
            AddHandler make_.Click, Sub() MakeVault()
            Content.AddAll(New Row(Nothing, make_, add_), _notice, _job, _driver, _list)
        End If
        Content.Show_(_notice, False)
        Content.Show_(_job, False)
        AddHandler add_.Click, Sub()
                                   Dim p = Shell.PickFolder(FindForm(), If(_sec, Tr("Choose the .sec folder"), Tr("Choose the vault's folder")))
                                   If p <> "" Then AddExisting(p)
                               End Sub
        AddHandler _install.Click, Sub() InstallDriver()
        AddHandler Session.Changed, AddressOf Rebuild
        AddHandler Disposed, Sub() RemoveHandler Session.Changed, AddressOf Rebuild
        Entered()
    End Sub

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _checking
        End Get
    End Property

    ''' <summary>Reads every file of a vault and reports the damaged ones. A locked vault is opened read-only for it.</summary>
    Friend Async Sub CheckVault(known As KnownVault)
        If _checking Then Return
        Dim m = Session.Find(known.Folder), store = TryCast(m?.Store, VaultStore), own As VaultStore = Nothing
        If m Is Nothing Then
            Using d As New PasswordDialog(Tr("Check {0}", TitleOf(known.Folder)), Tr("The vault opens read-only for the check and is locked again afterwards."), Tr("Check"),
                                          Sub(pw) own = VaultStore.Open(known.Folder, pw, True))
                If d.ShowDialog(FindForm()) <> DialogResult.OK Then Return
            End Using
            store = own
        End If
        If store Is Nothing Then Return
        _checking = True
        Notice("")
        Dim title_ = Tr("Checking {0}", TitleOf(known.Folder))
        Dim token = _job.Start(title_)
        Content.Show_(_job, True)
        Relayout(_job)
        ShowOnScreen(_job)
        Try
            Dim total = store.Totals().Bytes
            Dim result = Await Task.Run(Function() store.Check(_job.Reporter(title_, total), token))
            If result.Bad.Count = 0 AndAlso Not store.Damaged Then
                _job.Done(Tr("Everything is in order"), If(result.Files = 0, Tr("The vault is empty, and its file list is in order."),
                          Tr("All {0} files ({1}) were read and are exactly as they were saved.", result.Files, Fmt.Bytes(total))), Theme.Good)
            Else
                Dim list = String.Join(vbLf, result.Bad.Take(15)) & If(result.Bad.Count > 15, vbLf & "…", "")
                _job.Done(Tr("Damaged files found"),
                          If(store.Damaged, Tr("Part of the file list is damaged.") & vbLf, "") &
                          Tr("{0} of {1} files cannot be read correctly. Copy the rest to a safe place; restore these from a backup.", result.Bad.Count, result.Files) &
                          If(result.Bad.Count > 0, vbLf & list, ""), Theme.Danger)
            End If
            Log.Write($"Vault check: {result.Files} files, {result.Bad.Count} damaged")
        Catch ex As OperationCanceledException
            _job.Done(Tr("Cancelled"), Tr("Nothing was changed."), Theme.Warn)
        Catch ex As Exception When TypeOf ex Is ObjectDisposedException
            _job.Done(Tr("The check stopped"), Tr("The vault was locked during the check."), Theme.Warn)
        Catch ex As Exception
            Log.Write("Vault check failed", ex)
            _job.Done(Tr("The check stopped"), ex.Message, Theme.Danger)
        Finally
            own?.Dispose()
            _checking = False
        End Try
        If Not IsDisposed Then
            Relayout(_job)
            ShowOnScreen(_job)
        End If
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
        For Each known In Known_()
            _list.AddAll(MakeCard(known))
        Next
        If _sec AndAlso Known_().Count = 0 Then
            _list.AddAll(New Card(New TextLine(Tr("No .sec folders yet"), Theme.Section),
                                  New TextLine(Tr("Copy the encrypted folder from the phone to the PC, as it is, and add it here. Nothing in it is changed."), Nothing, True)))
        ElseIf Known_().Count = 0 Then
            _list.AddAll(New Card(New TextLine(Tr("No vaults yet"), Theme.Section),
                                  New TextLine(Tr("A vault is a folder with encrypted files. When you open it with the password, you see your files as usual; when you lock it, only unreadable data is left."), Nothing, True)))
        End If
        ResumeLayout()
        Arrange()
        AutoScrollPosition = New Point(-place.X, -place.Y)
    End Sub

    Private Function Known_() As List(Of KnownVault)
        Return If(_sec, AppSettings.Current.SecFolders, AppSettings.Current.Vaults)
    End Function

    Private Function Exists(folder As String) As Boolean
        Return If(_sec, SecFolder.IsSecFolder(folder), VaultStore.IsVault(folder))
    End Function

    Private Function MakeCard(known As KnownVault) As Card
        Dim m = Session.Find(known.Folder), sec = _sec, exists = Me.Exists(known.Folder)
        Dim head As New TextLine(TitleOf(known.Folder), Theme.Section) With {.OneLine = True}
        Dim state As New TextLine("", Theme.Bold)
        Dim buttons As New Row(Nothing)
        Dim more As New FlatButton("", Look.Quiet, "more") With {.AccessibleName = Tr("More")}
        AddHandler more.Click, Sub() ShowMenu(more, known)
        If m IsNot Nothing Then
            Dim text_ = If(m.IsDrive, Tr("Open as drive {0}", m.Letter & ":"), Tr("Open in the app"))
            If m.Store.IsReadOnly Then text_ &= " · " & Tr("read-only")
            state.Say(text_, Theme.Good)
            Dim look_ As New FlatButton(Tr("Open folder"), Look.Normal, "folder"), lock_ As New FlatButton(If(sec, Tr("Close"), Tr("Lock")), Look.Primary, "lock")
            AddHandler look_.Click, Sub() ShowVault(known.Folder, m)
            AddHandler lock_.Click, Sub() Session.LockVault(FindForm(), known.Folder, ask:=True)
            buttons.Controls.Add(look_)
            If sec Then
                Dim copy_ As New FlatButton(Tr("Copy into a vault"), Look.Normal, "in")
                AddHandler copy_.Click, Sub() CopyIntoVault(copy_, known)
                buttons.Controls.Add(copy_)
            End If
            buttons.Controls.Add(lock_)
        ElseIf exists Then
            state.Say(If(sec, Tr("Closed · opens read-only"), Tr("Locked")), Theme.Muted)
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
        Dim menu = Menus.Make(), m = Session.Find(known.Folder), sec = _sec, exists = Me.Exists(known.Folder)
        If m Is Nothing AndAlso exists Then
            If _ready Then Menus.Add(menu, Tr("Open only in the app"), Sub() OpenVault(known, False, False))
            If Not sec Then
                Menus.Add(menu, Tr("Open read-only"), Sub() OpenVault(known, _ready, True))
                Menus.Add(menu, Tr("Change password..."), Sub() ChangePassword(known))
                Menus.Add(menu, Tr("Second password..."), Sub() SecondPassword(known))
            End If
        End If
        If exists AndAlso Not sec Then Menus.Add(menu, Tr("Check all files..."), Sub() CheckVault(known)).Enabled = Not _checking
        If exists Then Menus.Add(menu, Tr("Show the encrypted folder"), Sub() Shell.Reveal(known.Folder))
        If m Is Nothing Then
            Menus.Add(menu, Tr("Remove from this list"), Sub()
                                                             Known_().Remove(known)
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
        If _sec AndAlso VaultStore.IsVault(folder) Then
            Notice(Tr("This is a BitBunker vault. Add it in Hidden drives."), Theme.Danger)
            Return
        ElseIf Not _sec AndAlso Not VaultStore.IsVault(folder) Then
            Notice(If(SecFolder.IsSecFolder(folder), Tr("This is an encrypted .sec folder. Add it in the .sec Viewer."), Tr("There is no BitBunker vault in this folder: {0}", folder)), Theme.Danger)
            Return
        ElseIf _sec AndAlso Not SecFolder.IsSecFolder(folder) Then
            If Directory.Exists(folder) Then Log.Write("Not a .sec folder: " & SecFolder.Describe(folder))
            Notice(Tr("This is not an encrypted .sec folder: {0}", folder), Theme.Danger)
            Return
        End If
        AppSettings.Current.Remember(folder, _sec)
        Notice("")
        Rebuild()
    End Sub

    Private Sub ChangePassword(known As KnownVault)
        Using d As New NewPasswordDialog(Tr("Change password"), Path.GetFileName(known.Folder), Tr("Change password"), True, Sub(old, pw) VaultStore.ChangePassword(known.Folder, old, pw))
            If d.ShowDialog(FindForm()) = DialogResult.OK Then Notice(Tr("The password was changed."), Theme.Good)
        End Using
    End Sub

    ''' <summary>The folder's name, without the ".sec" at its end.</summary>
    Friend Shared Function TitleOf(folder As String) As String
        Dim name_ = Path.GetFileName(folder)
        Return If(name_.Length > 4 AndAlso name_.EndsWith(".sec", StringComparison.OrdinalIgnoreCase), name_.Substring(0, name_.Length - 4), name_)
    End Function

    Friend Shared Function SecondPasswordDialog(folder As String) As NewPasswordDialog
        Return New NewPasswordDialog(Tr("Second password"),
            Tr("It opens other files in the same vault. Put harmless ones there, and if someone makes you open the vault, give this password: nothing in BitBunker shows that there is more.") & vbLf &
            Tr("Someone who examines the encrypted folder itself can see that it takes more space than the files shown.") & vbLf &
            Tr("If there is a second password already, it changes and its files stay. Be sure to type the main password first: with the second one in its place, your real files would be lost."),
            Tr("Set the second password"), True, Sub(main, second) VaultStore.SetSecondPassword(folder, main, second), Tr("Main password"), Tr("Second password"))
    End Function

    Private Sub SecondPassword(known As KnownVault)
        Using d = SecondPasswordDialog(known.Folder)
            If d.ShowDialog(FindForm()) = DialogResult.OK Then Notice(Tr("Ready. Now open the vault with the new password and put a few harmless files in, so that it does not look empty."), Theme.Good)
        End Using
    End Sub

    Private Sub CopyIntoVault(at As Control, known As KnownVault)
        Dim targets = Session.Writable()
        If targets.Length = 0 Then
            Notice(Tr("First open the vault that will take the files, and then press the button again."), Theme.Warn)
        ElseIf targets.Any(Function(t) Session.IsBusy(t)) Then
            Notice(Tr("Wait for the copy to finish, or cancel it first."), Theme.Warn)
        ElseIf targets.Length = 1 Then
            Session.CopyAll(FindForm(), known.Folder, targets(0))
        Else
            Dim menu = Menus.Make()
            For Each t In targets
                Dim target = t
                Menus.Add(menu, TitleOf(t), Sub() Session.CopyAll(FindForm(), known.Folder, target))
            Next
            menu.Show(at, New Point(0, at.Height))
        End If
    End Sub

    ''' <summary>From the menu next to the clock.</summary>
    Friend Sub OpenKnown(known As KnownVault)
        Dim m = Session.Find(known.Folder)
        If m IsNot Nothing Then ShowVault(known.Folder, m) Else OpenVault(known, _ready, False)
    End Sub

    Private Sub OpenVault(known As KnownVault, asDrive As Boolean, readOnly_ As Boolean)
        Notice("")
        Dim opened As MountedVault = Nothing, driveProblem = ""
        Using d As New PasswordDialog(Tr("Open {0}", TitleOf(known.Folder)), known.Folder, Tr("Open"),
            Sub(pw)
                Dim store As FileStore = If(_sec, CType(New SecFolder(known.Folder, pw), FileStore), VaultStore.Open(known.Folder, pw, readOnly_))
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
            If d.ShowDialog(FindForm()) <> DialogResult.OK Then
                If _sec Then Log.Write(".sec folder not opened: " & SecFolder.Describe(known.Folder))
                Return
            End If
        End Using
        Session.Add(known.Folder, opened)
        Dim sec = TryCast(opened.Store, SecFolder)
        If sec IsNot Nothing AndAlso driveProblem = "" Then
            Dim text_ = If(sec.NamesKnown, "", Tr("The original names could not be read, so the files got new ones, in the order of their dates. Their contents are not changed."))
            If sec.Skipped > 0 Then text_ = (text_ & " " & Tr("{0} files are not encrypted this way and are not shown.", sec.Skipped)).Trim()
            Notice(text_, Theme.Warn)
        ElseIf opened.Store.Damaged Then
            Notice(Tr("Part of this vault's file list is damaged, so it was opened read-only. Copy your files out to a safe place."), Theme.Warn)
        ElseIf driveProblem <> "" Then
            Notice(Tr("The drive could not be made, so the vault is open here in the app. {0}", driveProblem), Theme.Warn)
        End If
        ShowVault(known.Folder, opened)
    End Sub

    ''' <summary>The drive in Explorer, or the window of the app when there is no drive.</summary>
    Private Sub ShowVault(folder As String, m As MountedVault)
        If m.IsDrive Then Shell.OpenFolder(m.Letter & ":\") Else Session.Browse(FindForm(), folder)
    End Sub
End Class
