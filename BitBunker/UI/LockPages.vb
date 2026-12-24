Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Progress of a running job with a cancel button, and afterwards its result.</summary>
Public Class JobCard
    Inherits Card
    Private ReadOnly _title As New TextLine("", Theme.Bold)
    Private ReadOnly _bar As New Progress_()
    Private ReadOnly _detail As New TextLine("", Theme.Small, True)
    Private ReadOnly _cancel As New FlatButton(Tr("Cancel"))
    Private ReadOnly _show As New FlatButton(Tr("Show in folder"), Look.Normal, "folder")
    Private ReadOnly _cancelRow As Row, _showRow As Row
    Private _source As CancellationTokenSource
    Private _path As String = ""
    Private _next As Long

    Public Sub New()
        _cancelRow = New Row(Nothing, _cancel) With {.ToRight = True}
        _showRow = New Row(Nothing, _show)
        AddAll(_title, _bar, _detail, _cancelRow, _showRow)
        AddHandler _cancel.Click, Sub()
                                      _cancel.Enabled = False
                                      _source?.Cancel()
                                  End Sub
        AddHandler _show.Click, Sub() Shell.Reveal(_path)
    End Sub

    Public Function Start(title As String) As CancellationToken
        _source?.Dispose()
        _source = New CancellationTokenSource()
        Tint = Color.Empty
        _cancel.Enabled = True
        _bar.Value = 0
        Show_(_bar, True) : Show_(_cancelRow, True) : Show_(_showRow, False)
        _detail.Say("")
        _title.Say(title)
        Return _source.Token
    End Function

    ''' <summary>A progress reporter that updates the bar at most every 60 ms.</summary>
    Public Function Reporter(title As String, total As Long) As IProgress(Of Long)
        Return New Progress(Of Long)(Sub(done)
                                         If Environment.TickCount64 < _next OrElse _source Is Nothing Then Return
                                         _next = Environment.TickCount64 + 60
                                         _title.Say(title)
                                         _bar.Value = If(total <= 0, 0, done / total)
                                         _detail.Say(Tr("{0} of {1}", Fmt.Bytes(Math.Min(done, total)), Fmt.Bytes(total)))
                                     End Sub)
    End Function

    Public Sub Done(title As String, detail As String, color_ As Color, Optional path_ As String = "")
        _source?.Dispose()
        _source = Nothing
        Tint = color_
        _path = path_
        Show_(_bar, False) : Show_(_cancelRow, False) : Show_(_showRow, path_ <> "")
        _title.Say(title, color_)
        _detail.Say(detail)
        Invalidate(True)
    End Sub

    Public Sub CancelNow()
        _source?.Cancel()
    End Sub
End Class

Public Class LockPage
    Inherits Page

    Private ReadOnly _drop As New DropArea(Tr("Drop a folder here"), Tr("or click to choose one"), "folder")
    Private ReadOnly _target As New Field(Tr("Save as"))
    Private ReadOnly _pick As New FlatButton(Tr("Change..."))
    Private ReadOnly _a As New Field(Tr("Password"), True)
    Private ReadOnly _b As New Field(Tr("Password again"), True)
    Private ReadOnly _bar As New StrengthBar()
    Private ReadOnly _delete As New Tick(Tr("Delete the original folder after the vault has been checked"))
    Private ReadOnly _deleteNote As New TextLine(Tr("The folder is deleted for good, not moved to the Recycle Bin. On an SSD, traces of the old files may remain for a while."), Theme.Small, True)
    Private ReadOnly _go As New FlatButton(Tr("Lock folder"), Look.Primary, "lock")
    Private ReadOnly _form As New Card()
    Private ReadOnly _job As New JobCard()
    Private _running As Boolean

    Public Sub New()
        MyBase.New(Tr("Lock a folder"), Tr("Turns a whole folder into one encrypted .vault file."))
        Dim note As New Stack(_deleteNote) With {.Padding = New Padding(Px(30), 0, 0, 0)}
        _form.AddAll(_drop, Labeled(Tr("Save as"), New Row(_target, _target, _pick)), Labeled(Tr("Password"), _a), _bar, Labeled(Tr("Password again"), _b),
                     Stack.Spaced(_delete, 4), note,
                     New TextLine(Tr("If you forget the password, nobody can open the files again."), Theme.Small, True), Stack.Spaced(New Row(Nothing, _go) With {.ToRight = True}, 4))
        _form.Show_(note, False)
        Content.AddAll(_form, _job)
        Content.Show_(_job, False)
        AddHandler _drop.Click, Sub()
                                    Dim p = Shell.PickFolder(FindForm(), Tr("Choose the folder to lock"))
                                    If p <> "" Then Choose(p)
                                End Sub
        AddHandler _drop.Dropped, AddressOf Choose
        AddHandler _pick.Click, Sub()
                                    Dim p = Shell.PickSave(FindForm(), _target.Value)
                                    If p <> "" Then _target.Value = p
                                End Sub
        AddHandler _a.Box.TextChanged, Sub() _bar.Rate(_a.Value)
        AddHandler _delete.Changed, Sub() _form.Show_(note, _delete.Checked)
        AddHandler _a.Accepted, Sub() _b.Box.Focus()
        AddHandler _b.Accepted, Sub() Go()
        AddHandler _go.Click, Sub() Go()
        Arrange()
    End Sub

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _running
        End Get
    End Property

    Public Sub Choose(folder As String)
        If _running Then Return
        If Not Directory.Exists(folder) Then
            Report(Tr("That is not a folder"), Tr("Put the file in a folder first, then lock the folder."))
            Return
        End If
        Dim full = Path.GetFullPath(folder)
        If Path.GetDirectoryName(full) Is Nothing Then
            Report(Tr("A whole drive cannot be locked"), Tr("Choose a folder on the drive."))
            Return
        End If
        full = Path.TrimEndingDirectorySeparator(full)
        Content.Show_(_job, False)
        _drop.Chosen = full
        _drop.Detail = full
        _drop.Invalidate()
        _target.Value = Shell.FreePath(full & ".vault")
        If _a.Value = "" Then _a.Box.Focus()
    End Sub

    Private Sub Report(title As String, text_ As String)
        Content.Show_(_job, True)
        _job.Done(title, text_, Theme.Danger)
        Relayout(_job)
        ScrollControlIntoView(_job)
    End Sub

    Friend Sub FillForTest(folder As String, password As String, again As String, delete As Boolean)
        Choose(folder)
        _a.Value = password : _b.Value = again : _delete.Checked = delete
    End Sub

    Friend Async Function Go() As Task
        If _running Then Return
        Dim folder = _drop.Chosen, target = _target.Value.Trim(), pw = _a.Value
        Dim problem = ""
        If folder = "" Then
            problem = Tr("Choose a folder first.")
        ElseIf target = "" OrElse Not Path.IsPathFullyQualified(target) Then
            problem = Tr("Choose where to save the .vault file.")
        Else
            problem = NewPasswordDialog.CheckNew(pw, _b.Value)
        End If
        If problem = "" AndAlso _delete.Checked AndAlso Shell.IsProtected(folder) Then problem = Tr("This is a system folder or your whole user folder. It can be locked, but not deleted; untick the deletion.")
        If problem <> "" Then
            Report(Tr("Not yet"), problem)
            Return
        End If
        If Not target.EndsWith(".vault", StringComparison.OrdinalIgnoreCase) Then target &= ".vault"
        Dim remove = _delete.Checked
        If remove AndAlso Not AskDialog.Ask(FindForm(), Tr("Delete the original afterwards?"),
                Tr("After the .vault file has been made and checked, this folder is deleted for good:") & vbLf & vbLf & folder & vbLf & vbLf & Tr("From then on only the password opens the files."),
                Tr("Lock and delete"), Tr("Cancel"), danger:=True) Then Return

        _running = True
        _form.Enabled = False
        Content.Show_(_job, True)
        Dim token = _job.Start(Tr("Counting the files..."))
        ScrollControlIntoView(_job)
        Try
            Dim contents = Await Task.Run(Function() Scan(folder, token))
            CheckSpace(target, contents.Bytes)
            Dim one = _job.Reporter(Tr("Locking..."), contents.Bytes), two = _job.Reporter(Tr("Checking that it opens..."), contents.Bytes)
            Dim result = Await Task.Run(Function() EncryptFolder(folder, target, pw, one, two, token, contents))
            Log.Write($"Locked a folder: {result.Files} files, {result.Bytes} bytes, {result.Skipped.Count} links left out")
            Dim title = Tr("The folder is locked"), color_ = Theme.Good
            Dim text_ = target & vbLf & Tr("{0} files, {1}. The vault was read back and checked.", Fmt.Number(result.Files), Fmt.Bytes(result.Bytes))
            If result.Skipped.Count > 0 Then text_ &= vbLf & Tr("{0} links to other places were left out, for example: {1}", result.Skipped.Count, result.Skipped(0))
            If remove Then
                Dim problem_ = Await Task.Run(Function() RemoveOriginal(folder, contents))
                If problem_ = "" Then
                    text_ &= vbLf & Tr("The original folder was deleted.")
                Else
                    text_ &= vbLf & problem_
                    color_ = Theme.Warn
                End If
            Else
                text_ &= vbLf & Tr("The original folder is still there, unlocked.")
            End If
            _job.Done(title, text_, color_, target)
            _a.Wipe() : _b.Wipe() : _delete.Checked = False
            _drop.Chosen = "" : _target.Value = ""
        Catch ex As OperationCanceledException
            _job.Done(Tr("Cancelled"), Tr("Nothing was changed."), Theme.Warn)
        Catch ex As Exception
            Log.Write("Locking failed", ex)
            _job.Done(Tr("The folder was not locked"), ex.Message & vbLf & Tr("The original folder was not changed."), Theme.Danger)
        Finally
            _running = False
            _form.Enabled = True
            Relayout(_job)
            ScrollControlIntoView(_job)
        End Try
    End Function

    ''' <summary>"" when it went well.</summary>
    Private Shared Function RemoveOriginal(folder As String, contents As FolderScan) As String
        Try
            If contents.Skipped.Count > 0 Then Return Tr("The original folder was kept, because some links are not in the vault.")
            If Not Scan(folder).SameAs(contents) Then Return Tr("The original folder was kept, because something in it changed in the meantime.")
            FolderCrypto.DeleteTree(folder)
            Return ""
        Catch ex As Exception
            Log.Write("Could not delete the original folder", ex)
            Return Tr("Part of the original folder could not be deleted: {0}", ex.Message)
        End Try
    End Function

    Friend Shared Sub CheckSpace(target As String, needed As Long)
        Try
            Dim d As New DriveInfo(Path.GetPathRoot(Path.GetFullPath(target)))
            If d.AvailableFreeSpace < needed + needed \ 100 + (1L << 20) Then Throw New IOException(Tr("There is not enough free space on {0}: {1} are needed.", d.Name, Fmt.Bytes(needed)))
        Catch ex As ArgumentException
            ' a network path: Windows will say so if it gets full
        End Try
    End Sub

    Public Sub CancelJob()
        _job.CancelNow()
    End Sub
End Class

Public Class UnlockPage
    Inherits Page

    Private ReadOnly _drop As New DropArea(Tr("Drop a .vault file here"), Tr("or click to choose one"), "lock")
    Private ReadOnly _target As New Field(Tr("Unlock into"))
    Private ReadOnly _pick As New FlatButton(Tr("Change..."))
    Private ReadOnly _pw As New Field(Tr("Password"), True)
    Private ReadOnly _go As New FlatButton(Tr("Unlock"), Look.Primary, "unlock")
    Private ReadOnly _test As New FlatButton(Tr("Only check it"))
    Private ReadOnly _form As New Card()
    Private ReadOnly _job As New JobCard()
    Private _running As Boolean

    Public Sub New()
        MyBase.New(Tr("Unlock"), Tr("Brings the folder back from a .vault file."))
        _form.AddAll(_drop, Labeled(Tr("Unlock into"), New Row(_target, _target, _pick)), Labeled(Tr("Password"), _pw),
                     New TextLine(Tr("The .vault file stays as it is, so you can unlock it again."), Theme.Small, True),
                     Stack.Spaced(New Row(Nothing, _test, _go) With {.ToRight = True}, 4))
        Content.AddAll(_form, _job)
        Content.Show_(_job, False)
        AddHandler _drop.Click, Sub()
                                    Dim p = Shell.PickVaultFile(FindForm())
                                    If p <> "" Then Choose(p)
                                End Sub
        AddHandler _drop.Dropped, AddressOf Choose
        AddHandler _pick.Click, Sub()
                                    Dim p = Shell.PickFolder(FindForm(), Tr("Where should the unlocked folder go?"))
                                    If p <> "" Then _target.Value = Shell.FreePath(Path.Combine(p, If(_drop.Chosen = "", "BitBunker", Path.GetFileNameWithoutExtension(_drop.Chosen))))
                                End Sub
        AddHandler _pw.Accepted, Sub() Go(False)
        AddHandler _go.Click, Sub() Go(False)
        AddHandler _test.Click, Sub() Go(True)
        Arrange()
    End Sub

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _running
        End Get
    End Property

    Private Sub Report(title As String, text_ As String)
        Content.Show_(_job, True)
        _job.Done(title, text_, Theme.Danger)
        Relayout(_job)
        ScrollControlIntoView(_job)
    End Sub

    Public Sub Choose(file_ As String)
        If _running Then Return
        If Not File.Exists(file_) OrElse Not LooksLikeVault(file_) Then
            Report(Tr("This cannot be unlocked"), Tr("This is not a .vault file made by BitBunker."))
            Return
        End If
        Content.Show_(_job, False)
        _drop.Chosen = Path.GetFullPath(file_)
        _drop.Detail = Fmt.Bytes(New FileInfo(file_).Length)
        _drop.Invalidate()
        _target.Value = Shell.FreePath(Path.Combine(Path.GetDirectoryName(_drop.Chosen), Path.GetFileNameWithoutExtension(file_)))
        _pw.Box.Focus()
    End Sub

    Friend Sub FillForTest(file_ As String, password As String)
        Choose(file_)
        _pw.Value = password
    End Sub

    Friend Async Function Go(onlyCheck As Boolean) As Task
        If _running Then Return
        Dim source = _drop.Chosen, target = _target.Value.Trim(), pw = _pw.Value, problem = ""
        If source = "" Then
            problem = Tr("Choose a .vault file first.")
        ElseIf Not onlyCheck AndAlso (target = "" OrElse Not Path.IsPathFullyQualified(target)) Then
            problem = Tr("Choose where the unlocked folder should go.")
        ElseIf pw = "" Then
            problem = Tr("Type a password.")
        End If
        If problem <> "" Then
            Report(Tr("Not yet"), problem)
            Return
        End If
        _running = True
        _form.Enabled = False
        Content.Show_(_job, True)
        Dim token = _job.Start(Tr("Checking the password..."))
        ScrollControlIntoView(_job)
        Try
            Dim size = New FileInfo(source).Length
            If Not onlyCheck Then LockPage.CheckSpace(target, size)
            Dim report_ = _job.Reporter(If(onlyCheck, Tr("Checking..."), Tr("Unlocking...")), size)
            Dim result = Await Task.Run(Function() If(onlyCheck, VerifyVault(source, pw, report_, token), DecryptFolder(source, target, pw, report_, token)))
            Dim count = Tr("{0} files, {1}.", Fmt.Number(result.Files), Fmt.Bytes(result.Bytes))
            If onlyCheck Then
                _job.Done(Tr("The vault is fine"), count & " " & Tr("The password is right and nothing is damaged."), Theme.Good)
            Else
                _job.Done(Tr("The folder is unlocked"), target & vbLf & count, Theme.Good, target)
                _pw.Wipe()
            End If
        Catch ex As OperationCanceledException
            _job.Done(Tr("Cancelled"), Tr("Nothing was changed."), Theme.Warn)
        Catch ex As Exception
            Log.Write("Unlocking failed", ex)
            _job.Done(If(onlyCheck, Tr("There is a problem with the vault"), Tr("The folder was not unlocked")), ex.Message, Theme.Danger)
        Finally
            _running = False
            _form.Enabled = True
            Relayout(_job)
            ScrollControlIntoView(_job)
        End Try
    End Function

    Public Sub CancelJob()
        _job.CancelNow()
    End Sub
End Class
