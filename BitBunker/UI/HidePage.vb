Imports System.Drawing
Imports System.IO
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Steganography: hide encrypted files in a picture or behind a film, and get them back.</summary>
Public Class HidePage
    Inherits Page

    Private ReadOnly _mode As New Choices(0, Tr("Hide files"), Tr("Reveal files"))
    ' hide
    Private ReadOnly _hide As New Card()
    Private ReadOnly _what As New DropArea(Tr("Drop the folder or file to hide"), Tr("or click to choose a folder"), "folder")
    Private ReadOnly _whatFile As New FlatButton(Tr("Choose a single file"), Look.Normal, "file")
    Private ReadOnly _cover As New DropArea(Tr("Drop the photo that will carry it"), Tr("JPG, PNG or BMP; for a lot of data also a video or another file"), "picture")
    Private ReadOnly _method As New Choices(0, Tr("Inside the pixels"), Tr("At the end of the file"))
    Private ReadOnly _methodNote As New TextLine("", Theme.Small, True)
    Private ReadOnly _fit As New TextLine("", Theme.Bold)
    Private ReadOnly _output As New Field(Tr("Save as"))
    Private ReadOnly _pickOutput As New FlatButton(Tr("Change..."))
    Private ReadOnly _a As New Field(Tr("Password"), True)
    Private ReadOnly _b As New Field(Tr("Password again"), True)
    Private ReadOnly _bar As New StrengthBar()
    Private ReadOnly _go As New FlatButton(Tr("Hide"), Look.Primary, "eyeoff")
    ' reveal
    Private ReadOnly _reveal As New Card()
    Private ReadOnly _from As New DropArea(Tr("Drop the photo or file here"), Tr("or click to choose one"), "picture")
    Private ReadOnly _target As New Field(Tr("Put the files into"))
    Private ReadOnly _pickTarget As New FlatButton(Tr("Change..."))
    Private ReadOnly _pw As New Field(Tr("Password"), True)
    Private ReadOnly _goReveal As New FlatButton(Tr("Reveal"), Look.Primary, "eye")
    Private ReadOnly _job As New JobCard()
    Private _running As Boolean
    Private _how As HideMethod = HideMethod.InPixels
    Private _contents As FolderScan
    Private _room As Long = -1

    Public Sub New()
        MyBase.New(Tr("Hide in a photo"), Tr("Puts encrypted files inside an ordinary photo or video that still opens normally."))
        _hide.AddAll(_what, New Row(Nothing, _whatFile), _cover, Labeled(Tr("Where"), _method), _methodNote, _fit,
                     Labeled(Tr("Save as"), New Row(_output, _output, _pickOutput)), Labeled(Tr("Password"), _a), _bar, Labeled(Tr("Password again"), _b),
                     New TextLine(Tr("If you forget the password, nobody can open the files again."), Theme.Small, True), Stack.Spaced(New Row(Nothing, _go) With {.ToRight = True}, 4))
        _reveal.AddAll(_from, Labeled(Tr("Put the files into"), New Row(_target, _target, _pickTarget)), Labeled(Tr("Password"), _pw), Stack.Spaced(New Row(Nothing, _goReveal) With {.ToRight = True}, 4))
        Content.AddAll(_mode, _hide, _reveal, _job)
        Content.Show_(_reveal, False)
        Content.Show_(_job, False)
        _hide.Show_(_fit, False)
        AddHandler _mode.Changed, Sub(i) ShowMode(i)
        AddHandler _what.Click, Sub()
                                    Dim p = Shell.PickFolder(FindForm(), Tr("Choose the folder to hide"))
                                    If p <> "" Then ChooseWhat(p)
                                End Sub
        AddHandler _what.Dropped, Sub(p) ChooseWhat(p)
        AddHandler _whatFile.Click, Sub()
                                        Dim p = Shell.PickFile(FindForm(), Tr("Choose the file to hide"), False)
                                        If p <> "" Then ChooseWhat(p)
                                    End Sub
        AddHandler _cover.Click, Sub()
                                     Dim p = Shell.PickFile(FindForm(), Tr("Choose the photo or video"), True)
                                     If p <> "" Then ChooseCover(p)
                                 End Sub
        AddHandler _cover.Dropped, Sub(p) ChooseCover(p)
        AddHandler _method.Changed, Sub(i)
                                        _how = If(i = 0, HideMethod.InPixels, HideMethod.BehindFile)
                                        MethodChanged()
                                    End Sub
        AddHandler _pickOutput.Click, Sub()
                                          Dim p = Shell.PickSaveAny(FindForm(), _output.Value)
                                          If p <> "" Then _output.Value = p
                                      End Sub
        AddHandler _a.Box.TextChanged, Sub() _bar.Rate(_a.Value)
        AddHandler _a.Accepted, Sub() _b.Box.Focus()
        AddHandler _b.Accepted, Sub() HideNow()
        AddHandler _go.Click, Sub() HideNow()
        AddHandler _from.Click, Sub()
                                    Dim p = Shell.PickFile(FindForm(), Tr("Choose the photo or video"), True)
                                    If p <> "" Then ChooseFrom(p)
                                End Sub
        AddHandler _from.Dropped, Sub(p) ChooseFrom(p)
        AddHandler _pickTarget.Click, Sub()
                                          Dim p = Shell.PickFolder(FindForm(), Tr("Where should the files go?"))
                                          If p <> "" Then _target.Value = Shell.FreePath(Path.Combine(p, Tr("Revealed files")))
                                      End Sub
        AddHandler _pw.Accepted, Sub() RevealNow()
        AddHandler _goReveal.Click, Sub() RevealNow()
        MethodChanged()
        Arrange()
    End Sub

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _running
        End Get
    End Property

    Friend Sub ShowMode(index As Integer)
        If _running Then Return
        Content.Show_(_hide, index = 0)
        Content.Show_(_reveal, index = 1)
        Content.Show_(_job, False)
        AutoScrollPosition = Point.Empty
    End Sub

    Private Sub Report(title As String, text_ As String)
        Content.Show_(_job, True)
        _job.Done(title, text_, Theme.Danger)
        Relayout(_job)
        ShowOnScreen(_job)
    End Sub

    ' ---------- choices ----------

    Friend Async Function ChooseWhat(path_ As String) As Task
        If _running Then Return
        Dim full = Path.GetFullPath(path_)
        If Directory.Exists(full) AndAlso Path.GetDirectoryName(full) Is Nothing Then
            Report(Tr("Not yet"), Tr("Choose a folder on the drive."))
            Return
        End If
        Content.Show_(_job, False)
        _what.Chosen = Path.TrimEndingDirectorySeparator(full)
        _what.Detail = Tr("Counting the files...")
        _what.Invalidate()
        _contents = Nothing
        Dim mine = _what.Chosen
        Try
            Dim found = Await Task.Run(Function() ScanAny(mine))
            If _what.Chosen <> mine Then Return
            _contents = found
            _what.Detail = Fmt.Bytes(found.Bytes) & " · " & mine
        Catch ex As Exception
            Log.Write("Could not count the files", ex)
            If _what.Chosen = mine Then _what.Detail = ex.Message
        End Try
        _what.Invalidate()
        ShowFit()
    End Function

    Friend Sub ChooseCover(file_ As String)
        If _running Then Return
        If Not File.Exists(file_) Then
            Report(Tr("Not yet"), Tr("Choose a photo or a video, not a folder."))
            Return
        End If
        Content.Show_(_job, False)
        _cover.Chosen = Path.GetFullPath(file_)
        _room = -1
        If PixelData.IsPicture(file_) Then
            Try
                Dim s = PixelData.SizeOf(file_)
                _room = Capacity(s.Width, s.Height)
                _cover.Detail = $"{s.Width} × {s.Height} · " & Fmt.Bytes(New FileInfo(file_).Length)
            Catch ex As Exception
                Log.Write("Could not read a picture", ex)
                _cover.Detail = Fmt.Bytes(New FileInfo(file_).Length)
            End Try
        Else
            _cover.Detail = Fmt.Bytes(New FileInfo(file_).Length)
        End If
        _cover.Invalidate()
        If _room < 0 AndAlso _how = HideMethod.InPixels Then _method.Pick(1)
        MethodChanged()
    End Sub

    Private Sub MethodChanged()
        _methodNote.Say(If(_how = HideMethod.InPixels,
            Tr("Hard to notice, for small amounts. The photo is saved as a new PNG. Send it as a file: apps that shrink or convert photos destroy what is hidden."),
            Tr("For any amount, also videos. It looks and plays the same, but the file is larger, and an expert can see that something was added.")))
        If _cover.Chosen <> "" Then
            Dim folder = Path.GetDirectoryName(_cover.Chosen), name_ = Path.GetFileNameWithoutExtension(_cover.Chosen)
            _output.Value = Shell.FreePath(Path.Combine(folder, name_ & " (2)" & If(_how = HideMethod.InPixels, ".png", Path.GetExtension(_cover.Chosen))))
        End If
        ShowFit()
    End Sub

    ''' <summary>"" when the choice works.</summary>
    Private Function ShowFit() As String
        Dim text_ = "", color_ = Theme.Good, problem = ""
        If _how = HideMethod.InPixels AndAlso _cover.Chosen <> "" Then
            If _room < 0 Then
                problem = Tr("Pixels work only with a JPG, PNG or BMP picture.")
            ElseIf _contents Is Nothing Then
                text_ = Tr("Up to {0} fit in this photo.", Fmt.Bytes(_room))
                color_ = Theme.Muted
            Else
                Dim need = Estimate(_contents)
                If need > _room Then
                    problem = Tr("Too much: {0} are needed and {1} fit. Choose a larger photo, or the end of the file.", Fmt.Bytes(need), Fmt.Bytes(_room))
                Else
                    Dim part = need / _room
                    text_ = Tr("It fits: {0} of {1}.", Fmt.Bytes(need), Fmt.Bytes(_room))
                    If part > 0.4 Then
                        text_ &= " " & Tr("The less you hide, the harder it is to detect.")
                        color_ = Theme.Warn
                    End If
                End If
            End If
        End If
        If problem <> "" Then
            text_ = problem
            color_ = Theme.Danger
        End If
        _hide.Show_(_fit, text_ <> "")
        _fit.Say(text_, color_)
        Return problem
    End Function

    Friend Sub ChooseFrom(file_ As String)
        If _running Then Return
        If Not File.Exists(file_) Then
            Report(Tr("Not yet"), Tr("Choose a photo or a video, not a folder."))
            Return
        End If
        Content.Show_(_job, False)
        _from.Chosen = Path.GetFullPath(file_)
        _from.Detail = Fmt.Bytes(New FileInfo(file_).Length)
        _from.Invalidate()
        _target.Value = Shell.FreePath(Path.Combine(Path.GetDirectoryName(_from.Chosen), Tr("Revealed files")))
        _pw.Box.Focus()
    End Sub

    ' ---------- work ----------

    Friend Sub FillForTest(password As String, method As Integer)
        _method.Pick(method)
        _a.Value = password : _b.Value = password : _pw.Value = password
    End Sub
    Friend ReadOnly Property FitsForTest As Boolean
        Get
            Return ShowFit() = ""
        End Get
    End Property
    Friend ReadOnly Property OutputForTest As String
        Get
            Return _output.Value
        End Get
    End Property

    Friend Async Function HideNow() As Task
        If _running Then Return
        Dim source = _what.Chosen, cover = _cover.Chosen, output = _output.Value.Trim(), pw = _a.Value, how = _how, problem = ""
        If source = "" Then
            problem = Tr("Choose what to hide first.")
        ElseIf cover = "" Then
            problem = Tr("Choose the photo or video that will carry it.")
        ElseIf output = "" OrElse Not Path.IsPathFullyQualified(output) Then
            problem = Tr("Choose where to save the new file.")
        Else
            problem = ShowFit()
            If problem = "" Then problem = NewPasswordDialog.CheckNew(pw, _b.Value)
        End If
        If problem <> "" Then
            Report(Tr("Not yet"), problem)
            Return
        End If
        ' any other ending would mean that Windows shows it with the wrong program
        Dim ending = If(how = HideMethod.InPixels, ".png", Path.GetExtension(cover))
        If Not output.EndsWith(ending, StringComparison.OrdinalIgnoreCase) Then output &= ending

        _running = True
        _hide.Enabled = False : _mode.Enabled = False
        Content.Show_(_job, True)
        Dim token = _job.Start(Tr("Counting the files..."))
        ShowOnScreen(_job)
        Try
            Dim contents = Await Task.Run(Function() ScanAny(source, token))
            Dim coverSize = New FileInfo(cover).Length
            LockPage.CheckSpace(output, contents.Bytes * 3 + coverSize)
            Dim one = _job.Reporter(Tr("Encrypting..."), contents.Bytes), two = _job.Reporter(Tr("Checking that it opens..."), contents.Bytes)
            Dim three = _job.Reporter(Tr("Hiding..."), Estimate(contents) + coverSize)
            Dim result = Await Task.Run(Function() HiddenFiles.Hide(source, contents, cover, output, how, pw, one, two, three, token))
            Log.Write($"Hid files ({how}): {result.Files} files, {result.Bytes} bytes")
            Dim text_ = output & vbLf & Tr("Files: {0} ({1}). They were read back and checked.", Fmt.Number(result.Files), Fmt.Bytes(result.Bytes))
            If result.Skipped.Count > 0 Then text_ &= vbLf & Tr("{0} links were left out.", result.Skipped.Count)
            text_ &= vbLf & Tr("Your original files and photo are still there. Do not share the original photo: comparing the two shows that something is different.")
            _job.Done(Tr("The files are hidden"), text_, Theme.Good, output)
            _a.Wipe() : _b.Wipe()
            _what.Chosen = "" : _cover.Chosen = "" : _output.Value = "" : _contents = Nothing : _room = -1
            ShowFit()
        Catch ex As OperationCanceledException
            _job.Done(Tr("Cancelled"), Tr("Nothing was changed."), Theme.Warn)
        Catch ex As Exception
            Log.Write("Hiding failed", ex)
            _job.Done(Tr("The files were not hidden"), ex.Message, Theme.Danger)
        Finally
            EndJob()
        End Try
    End Function

    Friend Async Function RevealNow() As Task
        If _running Then Return
        Dim source = _from.Chosen, target = _target.Value.Trim(), pw = _pw.Value, problem = ""
        If source = "" Then
            problem = Tr("Choose the photo or file first.")
        ElseIf target = "" OrElse Not Path.IsPathFullyQualified(target) Then
            problem = Tr("Choose where the files should go.")
        ElseIf pw = "" Then
            problem = Tr("Type a password.")
        End If
        If problem <> "" Then
            Report(Tr("Not yet"), problem)
            Return
        End If
        _running = True
        _reveal.Enabled = False : _mode.Enabled = False
        Content.Show_(_job, True)
        Dim token = _job.Start(Tr("Looking for hidden files..."))
        ShowOnScreen(_job)
        Try
            Dim progress = _job.Reporter(Tr("Taking the files out..."), New FileInfo(source).Length)
            Dim result = Await Task.Run(Function() HiddenFiles.Reveal(source, target, pw, progress, token))
            Log.Write($"Revealed {result.Files} files")
            _job.Done(Tr("The files are back"), target & vbLf & Tr("Files: {0} ({1}).", Fmt.Number(result.Files), Fmt.Bytes(result.Bytes)), Theme.Good, target)
            _pw.Wipe()
        Catch ex As OperationCanceledException
            _job.Done(Tr("Cancelled"), Tr("Nothing was changed."), Theme.Warn)
        Catch ex As NothingHiddenException
            _job.Done(Tr("Nothing found"), ex.Message, Theme.Warn)
        Catch ex As Exception
            Log.Write("Revealing failed", ex)
            _job.Done(Tr("The files could not be taken out"), ex.Message, Theme.Danger)
        Finally
            EndJob()
        End Try
    End Function

    Private Sub EndJob()
        _running = False
        _hide.Enabled = True : _reveal.Enabled = True : _mode.Enabled = True
        Relayout(_job)
        ShowOnScreen(_job)
    End Sub
End Class
