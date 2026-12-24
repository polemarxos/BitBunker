Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' BitBunker.exe --selftest folder [drive]: uses the real windows with sample files, looks for cut-off texts,
''' and saves pictures of every screen. "drive" also makes a real drive (needs WinFsp).
''' </summary>
Public Module SelfTest

    Private ReadOnly _lines As New List(Of String)
    Private _bad As Integer
    Private _out As String

    Private Sub Check(name As String, ok As Boolean, Optional detail As String = "")
        _lines.Add(If(ok, "ok    ", "FAIL  ") & name & If(detail = "", "", "  " & detail))
        ' also at once, so that a test that hangs shows how far it came
        File.WriteAllLines(Path.Combine(_out, "selftest.txt"), _lines)
        If Not ok Then _bad += 1
    End Sub

    Private Sub Wait(job As Task)
        Dim w = Stopwatch.StartNew()
        While Not job.IsCompleted AndAlso w.Elapsed.TotalMinutes < 6
            Application.DoEvents()
            Threading.Thread.Sleep(5)
        End While
        job.GetAwaiter().GetResult()
        Application.DoEvents()
    End Sub

    Public Function Run(folder As String, options As String()) As Integer
        _out = Path.GetFullPath(folder)
        Directory.CreateDirectory(_out)
        AppSettings.DataFolder = Path.Combine(_out, "data")
        Dim work = Path.Combine(_out, "work")
        Try
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException)
            If Directory.Exists(work) Then Directory.Delete(work, True)
            Directory.CreateDirectory(work)
            If options.Contains("drive") Then
                DriveTest(work)
                WindowsTest(work)
                CrashTest(work)
                If Not options.Contains("short") Then MediaTest(work)
            Else
                For Each language_ In {"el", "en"}
                    For Each look In {1, 2}
                        Screens(work, language_, look)
                    Next
                Next
            End If
        Catch ex As Exception
            Check("finished without an exception", False, ex.ToString())
        End Try
        File.WriteAllLines(Path.Combine(_out, "selftest.txt"), _lines.Append(If(_bad = 0, "ALL OK", _bad & " PROBLEMS")))
        Return If(_bad = 0, 0, 1)
    End Function

    Private Sub Picture(f As Form, name As String)
        f.Refresh()
        Application.DoEvents()
        Audit(f, name)
        Using b As New Bitmap(f.ClientSize.Width, f.ClientSize.Height), whole As New Bitmap(f.Width, f.Height)
            f.DrawToBitmap(whole, New Rectangle(0, 0, f.Width, f.Height))
            Dim at = f.PointToScreen(Point.Empty)
            Using g = Graphics.FromImage(b)
                g.DrawImage(whole, f.Left - at.X, f.Top - at.Y)
            End Using
            b.Save(Path.Combine(_out, name & ".png"))
        End Using
    End Sub

    ''' <summary>Looks for texts that do not fit, controls outside their parent and controls on top of each other.</summary>
    Private Sub Audit(root As Control, name As String)
        For Each c As Control In root.Controls
            If Not c.Visible Then Continue For
            Dim where = name & " / " & c.GetType().Name & " """ & If(c.Text.Length > 40, c.Text.Substring(0, 40), c.Text) & """"
            If TypeOf c Is FlatButton AndAlso c.Text <> "" AndAlso Not TypeOf c Is Picker AndAlso Not TypeOf c Is NavButton Then
                Dim need = TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width + If(DirectCast(c, FlatButton).GlyphName = "", Px(12), Px(34))
                If need > c.Width Then Check(where, False, $"text needs {need}, has {c.Width}")
                need = DirectCast(c, FlatButton).TextLeft + TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width
                If need > c.Width Then Check(where, False, $"text is drawn up to {need}, the button ends at {c.Width}")
            ElseIf TypeOf c Is NavButton OrElse TypeOf c Is Picker Then
                Dim need = TextRenderer.MeasureText(c.Text, c.Font, Size.Empty, TextFormatFlags.NoPadding).Width + If(TypeOf c Is Picker, Px(38), Px(52))
                If need > c.Width Then Check(where, False, $"text needs {need}, has {c.Width}")
            ElseIf TypeOf c Is TextLine AndAlso Not DirectCast(c, TextLine).OneLine AndAlso Not c.GetType().Name = "SideLabel" Then
                Dim need = DirectCast(c, TextLine).HeightFor(c.Width)
                If need > c.Height + 1 Then Check(where, False, $"height needs {need}, has {c.Height}")
            ElseIf TypeOf c Is DropArea Then
                Dim need = TextRenderer.MeasureText(c.Text, Theme.Section).Width
                If need > c.Width - Px(28) Then Check(where, False, "drop title too wide")
            End If
            If Not TypeOf root Is Page AndAlso (c.Right > root.ClientSize.Width + 1 OrElse c.Bottom > root.ClientSize.Height + 1 OrElse c.Left < 0 OrElse c.Top < 0) Then
                Check(where, False, $"outside its parent {c.Bounds} in {root.ClientSize}")
            End If
            For Each d As Control In root.Controls
                If d IsNot c AndAlso d.Visible AndAlso root.Controls.GetChildIndex(d) > root.Controls.GetChildIndex(c) AndAlso
                   Rectangle.Intersect(c.Bounds, d.Bounds).Width > 1 AndAlso Rectangle.Intersect(c.Bounds, d.Bounds).Height > 1 AndAlso Not TypeOf root Is Field Then
                    Check(where, False, "overlaps " & d.GetType().Name & " """ & d.Text & """")
                End If
            Next
            If TypeOf c Is Page AndAlso DirectCast(c, Page).HorizontalScroll.Visible Then Check(where, False, "has a sideways scroll bar")
            If Not TypeOf c Is ListView Then Audit(c, name)
        Next
    End Sub

    Private Sub Screens(work As String, language_ As String, look As Integer)
        Dim tag = language_ & If(look = 1, "-light-", "-dark-")
        Dim root = Path.Combine(work, tag.TrimEnd("-"c)), pw = "Σωστό Άλογο 42 Μπαταρία"
        Dim src = Path.Combine(root, If(language_ = "el", "Οικογενειακά έγγραφα", "Family documents"))
        Directory.CreateDirectory(Path.Combine(src, "Φωτογραφίες"))
        File.WriteAllText(Path.Combine(src, "Σημειώσεις.txt"), "γειά σου")
        File.WriteAllBytes(Path.Combine(src, "Φωτογραφίες", "Καλοκαίρι.jpg"), RandomNumberGenerator.GetBytes(3_456_789))
        File.WriteAllBytes(Path.Combine(src, "Συμβόλαιο.pdf"), RandomNumberGenerator.GetBytes(734_000))
        AppSettings.Current.Vaults.Clear()
        AppSettings.Current.Language = language_
        AppSettings.Current.Theme = look
        Lang.Init(language_)
        Theme.Init(look)
        VaultsPage.ReadyOverride = False
        Dim answers As New List(Of String), reply = True
        AskDialog.AutoAnswer = Function(q)
                                   answers.Add(q)
                                   Return reply
                               End Function
        Dim f As New MainForm()
        f.Show()
        Application.DoEvents()
        Dim vaults_ = DirectCast(f.PageAt(0), VaultsPage)

        f.Go(0)
        Picture(f, tag & "6-drives-empty")
        Dim v = Path.Combine(root, If(language_ = "el", "Το χρηματοκιβώτιό μου", "My safe")), v2 = Path.Combine(root, "Backup 2026")
        VaultStore.Create(v, pw)
        VaultStore.Create(v2, pw)
        vaults_.AddExisting(v)
        vaults_.AddExisting(v2)
        AppSettings.Current.Remember(Path.Combine(root, "USB"))
        VaultsPage.ReadyOverride = True
        f.Go(0)
        Session.Add(v, New MountedVault(VaultStore.Open(v, pw), ""))
        Picture(f, tag & "7-drives")
        vaults_.CheckVault(AppSettings.Current.Vaults.First(Function(k) k.Folder = Path.GetFullPath(v)))
        Dim waited = Stopwatch.StartNew()
        While vaults_.IsBusy AndAlso waited.Elapsed.TotalSeconds < 30
            Application.DoEvents()
            Threading.Thread.Sleep(5)
        End While
        Check(tag & "check of an empty vault", Not vaults_.IsBusy)
        Picture(f, tag & "7-check")

        Session.Browse(f, v)
        Dim b = Application.OpenForms.OfType(Of BrowseForm)().First()
        Wait(b.BringIn({src}))
        Wait(b.BringIn(Directory.GetFiles(src)))
        b.SelectAllForTest()
        Picture(b, tag & "8-browse")
        Dim photos = Path.Combine(root, "photos")
        Directory.CreateDirectory(photos)
        For i = 1 To 3
            MakePhoto(Path.Combine(photos, $"IMG_{i:000}.jpg"), i)
        Next
        Wait(b.BringIn(Directory.GetFiles(photos)))
        AppSettings.Current.Thumbnails = True
        b.ShowViewForTest()
        Wait(b.ThumbsForTest())
        Application.DoEvents()
        Check(tag & "pictures of the photos", b.ThumbCountForTest = 3, b.ThumbCountForTest.ToString())
        Picture(b, tag & "8-browse-pictures")
        AppSettings.Current.Thumbnails = False
        b.ShowViewForTest()
        Dim out_ = Path.Combine(root, "out")
        Directory.CreateDirectory(out_)
        Wait(b.CopyOut(out_))
        Check(tag & "in and out of the vault", File.ReadAllBytes(Path.Combine(src, "Συμβόλαιο.pdf")).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(out_, "Συμβόλαιο.pdf"))) AndAlso
              File.Exists(Path.Combine(out_, Path.GetFileName(src), "Φωτογραφίες", "Καλοκαίρι.jpg")))
        Check(tag & "locks", Session.LockVault(f, v, ask:=True) AndAlso Session.Count = 0 AndAlso Not Application.OpenForms.OfType(Of BrowseForm)().Any())
        Using again = VaultStore.Open(v, pw)
            Check(tag & "files are there after locking", again.Totals().Files = 8, again.Totals().ToString())
        End Using

        SecTest(f, DirectCast(f.PageAt(1), VaultsPage), root, v, pw, tag)
        HideTest(f, DirectCast(f.PageAt(2), HidePage), root, src, pw, tag)

        f.Go(3)
        Picture(f, tag & "9-settings")
        With DirectCast(f.PageAt(3), SettingsPage)
            .AutoScrollPosition = New Point(0, 5000)
            Picture(f, tag & "9-settings-end")
            .AutoScrollPosition = Point.Empty
        End With
        ' a new version is waiting: the notice under the menu leads to the update, at the top of Settings
        Updater.Available = New UpdateInfo With {.Version = New Version(9, 9, 9), .Notes = "- " & Tr("Check all files...")}
        f.ChangeLook()
        f.Go(0)
        Picture(f, tag & "9-update-notice")
        Dim notice = f.Controls.OfType(Of Panel)().SelectMany(Function(p) p.Controls.OfType(Of UpdateNotice)()).FirstOrDefault()
        Check(tag & "update notice is shown", notice IsNot Nothing AndAlso notice.Visible)
        If notice IsNot Nothing Then notice.Focus() : SendKeys.SendWait("{ENTER}") : Application.DoEvents()
        Picture(f, tag & "9-update-settings")
        Updater.Available = Nothing
        f.ChangeLook()
        ' small window: everything must still be reachable by scrolling
        f.Size = f.MinimumSize
        For i = 0 To 3
            f.Go(i)
            Picture(f, tag & "small-" & i)
        Next

        For Each d In {CType(New PasswordDialog(Tr("Open {0}", "Backup 2026"), v2, Tr("Open"), Sub(x)
                                                                                                End Sub), DialogBase),
                       New NewPasswordDialog(Tr("Change password"), "Backup 2026", Tr("Change password"), True, Sub(x, y)
                                                                                                                End Sub),
                       VaultsPage.SecondPasswordDialog(v2),
                       New AskDialog(Tr("Delete from the vault?"), src & vbLf & Tr("This cannot be undone."), Tr("Delete"), Tr("Cancel"), True)}
            d.Show()
            Picture(d, tag & "dialog-" & d.GetType().Name & If(d.Height > Px(480), "-second", ""))
            d.Close()
            d.Dispose()
        Next
        ' change of language and colours while running
        AppSettings.Current.Theme = 3 - look
        f.ChangeLook()
        Application.DoEvents()
        Check(tag & "look changes while running", f.Controls.Count = 2)
        f.Close()
        Check(tag & "closed", f.IsDisposed)
        f.Dispose()
    End Sub

    ''' <summary>A folder like the ones a phone makes: random names, one key for all files.</summary>
    Private Sub MakeSec(folder As String, password As String, files As IEnumerable(Of Byte()))
        Directory.CreateDirectory(folder)
        Dim salt = RandomNumberGenerator.GetBytes(16), day = New DateTime(2024, 5, 1, 9, 0, 0, DateTimeKind.Utc)
        Using a = Aes.Create()
            a.Key = Rfc2898DeriveBytes.Pbkdf2(System.Text.Encoding.UTF8.GetBytes(password), salt, 100001, HashAlgorithmName.SHA256, 32)
            For Each data As Byte() In {New Byte() {}}.Concat(files)
                Dim start = RandomNumberGenerator.GetBytes(16)
                Array.Clear(start, 12, 4)
                Dim pad(((data.Length + 15) \ 16) * 16 - 1) As Byte
                For b = 0 To pad.Length \ 16 - 1
                    start.CopyTo(pad, b * 16)
                    Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(pad.AsSpan(b * 16 + 12), b)
                Next
                pad = a.EncryptEcb(pad, PaddingMode.None)
                Dim name_ = Convert.ToBase64String(RandomNumberGenerator.GetBytes(If(data.Length = 0, 20, 30))).TrimEnd("="c).Replace("+"c, "-"c).Replace("/"c, "_"c)
                Dim target = Path.Combine(folder, name_)
                File.WriteAllBytes(target, salt.Concat(start).Concat(RandomNumberGenerator.GetBytes(4)).Concat(data.Select(Function(x, i) x Xor pad(i))).ToArray())
                File.SetLastWriteTimeUtc(target, day)
                day = day.AddDays(3)
            Next
        End Using
    End Sub

    Private Function SecSamples() As Byte()()
        Return {New Byte() {0, 0, 0, 24}.Concat(System.Text.Encoding.ASCII.GetBytes("ftypmp42")).Concat(RandomNumberGenerator.GetBytes(3_000_001)).ToArray(),
                New Byte() {255, 216, 255, 224}.Concat(RandomNumberGenerator.GetBytes(700_000)).ToArray(),
                System.Text.Encoding.UTF8.GetBytes("Καλημέρα, αυτό είναι ένα μικρό κείμενο.")}
    End Function

    Private Sub SecTest(f As MainForm, secPage As VaultsPage, root As String, v As String, pw As String, tag As String)
        Dim sec = Path.Combine(root, If(AppSettings.Current.Language = "el", "Διακοπές.sec", "Holidays.sec")), files = SecSamples()
        MakeSec(sec, "12345678", files)
        f.Go(1)
        Picture(f, tag & "7-sec-empty")
        secPage.AddExisting(sec)
        Session.Add(sec, New MountedVault(New SecFolder(sec, "12345678"), ""))
        Session.Add(v, New MountedVault(VaultStore.Open(v, pw), ""))
        f.Go(1)
        Picture(f, tag & "7-sec")
        f.Go(0)
        Session.CopyAll(f, sec, v)
        Dim b = Application.OpenForms.OfType(Of BrowseForm)().First(), w = Stopwatch.StartNew()
        Check(tag & "copy from .sec is running, so it is not locked under it", Session.IsBusy(sec) AndAlso Session.IsBusy(v) AndAlso Not Session.LockVault(f, sec, ask:=False))
        While b.IsBusy AndAlso w.Elapsed.TotalSeconds < 60
            Application.DoEvents()
            Threading.Thread.Sleep(5)
        End While
        Picture(b, tag & "8-copied-from-sec")
        Dim s = Session.Find(v).Store, name_ = "\" & VaultsPage.TitleOf(sec) & "\" & Tr("Video") & " 1.mp4", n = s.Find(name_)
        Dim got(files(0).Length - 1) As Byte
        Check(tag & "copied from .sec into the vault", n IsNot Nothing AndAlso s.Read(n, 0, got, 0, got.Length) = got.Length AndAlso got.AsSpan().SequenceEqual(files(0)))
        ' everything at once in the middle of a copy
        Session.CopyAll(f, sec, v)
        Session.LockAll(Nothing, ask:=False, force:=True)
        Application.DoEvents()
        Check(tag & "locks everything during a copy", Session.Count = 0 AndAlso Not Application.OpenForms.OfType(Of BrowseForm)().Any())
        Using again = VaultStore.Open(v, pw)
            Dim second_ = again.Find("\" & VaultsPage.TitleOf(sec) & " (2)")
            Check(tag & "no half files after that", Not again.Damaged AndAlso (second_ Is Nothing OrElse again.List(second_).All(Function(x) again.Read(x, x.Size - 1, New Byte(0) {}, 0, 1) = 1)))
        End Using
        AppSettings.Current.SecFolders.RemoveAll(Function(k) k.Folder = sec)
    End Sub

    ''' <summary>A photo-like picture: soft colours and circles.</summary>
    Private Sub MakePhoto(file_ As String, seed As Integer)
        Dim rnd As New Random(seed), tints = {Color.SteelBlue, Color.SeaGreen, Color.Peru, Color.MediumPurple}
        Using b As New Bitmap(1600, 1200), g = Graphics.FromImage(b), brush_ As New Drawing2D.LinearGradientBrush(New Rectangle(0, 0, 1600, 1200), tints(seed Mod 4), Color.LightGoldenrodYellow, 35.0F * seed)
            g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
            g.FillRectangle(brush_, 0, 0, 1600, 1200)
            For i = 1 To 40
                Using p As New SolidBrush(Color.FromArgb(70, rnd.Next(256), rnd.Next(256), rnd.Next(256)))
                    Dim r = rnd.Next(60, 300)
                    g.FillEllipse(p, rnd.Next(1600) - r \ 2, rnd.Next(1200) - r \ 2, r, r)
                End Using
            Next
            b.Save(file_, Imaging.ImageFormat.Jpeg)
        End Using
    End Sub

    Private Sub HideTest(f As MainForm, page_ As HidePage, root As String, src As String, pw As String, tag As String)
        ' a photo-like JPG: soft colours with some noise, marked "turn me" like a phone's
        Dim jpg = Path.Combine(root, "IMG_2026.jpg"), rnd As New Random(5)
        Using b As New Bitmap(2400, 1800, Imaging.PixelFormat.Format24bppRgb), g = Graphics.FromImage(b), brush_ As New Drawing2D.LinearGradientBrush(New Rectangle(0, 0, 2400, 1800), Color.SkyBlue, Color.DarkOliveGreen, 70.0F)
            g.FillRectangle(brush_, 0, 0, 2400, 1800)
            For i = 1 To 6000
                Using p As New SolidBrush(Color.FromArgb(40, rnd.Next(256), rnd.Next(256), rnd.Next(256)))
                    g.FillEllipse(p, rnd.Next(2400), rnd.Next(1800), 60, 60)
                End Using
            Next
            Dim note = DirectCast(Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(GetType(Imaging.PropertyItem)), Imaging.PropertyItem)
            note.Id = &H112 : note.Type = 3 : note.Len = 2 : note.Value = {6, 0}
            b.SetPropertyItem(note)
            b.Save(jpg, Imaging.ImageFormat.Jpeg)
        End Using
        Dim small_ = Path.Combine(src, "Συμβόλαιο.pdf")
        f.Go(2)
        Picture(f, tag & "a-hide-empty")
        Wait(page_.HideNow())
        Wait(page_.ChooseWhat(src))
        Wait(page_.ChooseCover(jpg))
        page_.FillForTest(pw, 0)
        Dim made = page_.OutputForTest
        Check(tag & "says that it does not fit", Not page_.FitsForTest)
        Wait(page_.HideNow())
        Check(tag & "too much for the photo is refused", Not File.Exists(made))
        page_.AutoScrollPosition = Point.Empty
        Picture(f, tag & "b-hide-too-much")
        Wait(page_.ChooseWhat(small_))
        page_.AutoScrollPosition = Point.Empty
        Picture(f, tag & "c-hide-ready")
        Wait(page_.HideNow())
        Dim result = page_.Content.Controls.OfType(Of JobCard)().First(), seen = page_.RectangleToClient(result.RectangleToScreen(result.ClientRectangle))
        Check(tag & "the result is on the screen", seen.Top >= 0 AndAlso seen.Bottom <= page_.ClientSize.Height, seen.ToString())
        Check(tag & "hidden in the pixels", File.Exists(made) AndAlso made.EndsWith(".png"))
        Picture(f, tag & "d-hide-done")
        Dim a = PixelData.Load(jpg), c = PixelData.Load(made), most = 0
        For i = 0 To a.Samples.Length - 1
            most = Math.Max(most, Math.Abs(CInt(a.Samples(i)) - c.Samples(i)))
        Next
        Check(tag & "photo looks the same and stands upright", most = 1 AndAlso c.Width = 1800 AndAlso c.Height = 2400, $"largest difference {most}, {c.Width}x{c.Height}")

        Wait(page_.ChooseWhat(src))
        Wait(page_.ChooseCover(jpg))
        page_.FillForTest(pw, 1)
        Dim behind = page_.OutputForTest
        Wait(page_.HideNow())
        Check(tag & "hidden behind the file", File.Exists(behind) AndAlso behind.EndsWith(".jpg") AndAlso PixelData.Load(behind).Samples.AsSpan().SequenceEqual(a.Samples))

        page_.ShowMode(1)
        Dim out_ = Path.Combine(root, Tr("Revealed files"))
        page_.ChooseFrom(jpg)
        page_.FillForTest(pw, 0)
        Wait(page_.RevealNow())
        Check(tag & "nothing in an ordinary photo", Not Directory.Exists(out_))
        page_.ChooseFrom(made)
        page_.FillForTest("wrong password", 0)
        Wait(page_.RevealNow())
        Check(tag & "wrong password finds nothing", Not Directory.Exists(out_))
        Picture(f, tag & "e-reveal-nothing")
        page_.FillForTest(pw, 0)
        Wait(page_.RevealNow())
        Check(tag & "revealed from the pixels", File.Exists(Path.Combine(out_, "Συμβόλαιο.pdf")) AndAlso File.ReadAllBytes(Path.Combine(out_, "Συμβόλαιο.pdf")).AsSpan().SequenceEqual(File.ReadAllBytes(small_)))
        Picture(f, tag & "f-reveal-done")
        page_.ChooseFrom(behind)
        page_.FillForTest(pw, 0)
        Wait(page_.RevealNow())
        Check(tag & "revealed from behind the file", File.Exists(Path.Combine(out_ & " (2)", "Φωτογραφίες", "Καλοκαίρι.jpg")))
        Check(tag & "no leftovers", Directory.GetFiles(root, "*.part").Length = 0)
        ' a song without ffmpeg: the page offers to install it
        Dim song = Path.Combine(root, "song.mp3")
        File.WriteAllBytes(song, RandomNumberGenerator.GetBytes(50_000))
        page_.ShowMode(0)
        Wait(page_.ChooseCover(song))
        page_.FillForTest(pw, 0)
        page_.AutoScrollPosition = Point.Empty
        Picture(f, tag & "g-hide-song")
        Check(tag & "asks for ffmpeg", Not page_.FitsForTest)
    End Sub

    ''' <summary>The addresses of all open Explorer windows.</summary>
    Private Function ExplorerWindows() As String
        Dim app = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")), found As New List(Of String)
        Dim all = CallByName(app, "Windows", CallType.Method)
        For i = 0 To CInt(CallByName(all, "Count", CallType.Get)) - 1
            Dim w = CallByName(all, "Item", CallType.Method, i)
            If w IsNot Nothing Then found.Add(CStr(CallByName(w, "LocationURL", CallType.Get)))
        Next
        Return String.Join(" | ", found)
    End Function

    Private Function Tool(ParamArray a As String()) As Boolean
        Dim i As New ProcessStartInfo(Media.Ffmpeg) With {.CreateNoWindow = True}
        For Each x In {"-v", "error", "-nostdin", "-y"}.Concat(a)
            i.ArgumentList.Add(x)
        Next
        Using p = Process.Start(i)
            p.WaitForExit()
            Return p.ExitCode = 0
        End Using
    End Function

    ''' <summary>The real ffmpeg, downloaded by the app, and the real page: a song and a film.</summary>
    Private Sub MediaTest(work As String)
        Dim got = FfmpegSupport.InstallAsync(Nothing, Threading.CancellationToken.None)
        Wait(got)
        Check("ffmpeg is in the tools folder", FfmpegSupport.IsReady() AndAlso File.Exists(Path.Combine(DriveSupport.ToolsFolder(), "ffmpeg.exe")))
        Lang.Init("en")
        Theme.Init(1)
        AskDialog.AutoAnswer = Function(q) True
        Dim song = Path.Combine(work, "τραγούδι.mp3"), film = Path.Combine(work, "film.mp4"), secret = Path.Combine(work, "secret.pdf"), pw = "Σωστό Άλογο 42"
        File.WriteAllBytes(secret, RandomNumberGenerator.GetBytes(40_000))
        Check("samples made", Tool("-f", "lavfi", "-i", "sine=f=440:r=44100:d=20", "-ac", "2", song) AndAlso
              Tool("-f", "lavfi", "-i", "testsrc=s=640x360:r=25:d=20", "-f", "lavfi", "-i", "sine=f=300:r=48000:d=20", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-ac", "2", film))
        Dim f As New MainForm()
        f.Show()
        f.Go(2)
        Dim page_ = DirectCast(f.PageAt(2), HidePage)
        For Each cover In {song, film}
            page_.ShowMode(0)
            Wait(page_.ChooseWhat(secret))
            Wait(page_.ChooseCover(cover))
            page_.FillForTest(pw, 0)
            Check("fits in " & Path.GetFileName(cover), page_.FitsForTest)
            page_.AutoScrollPosition = Point.Empty
            Picture(f, "media-" & KindOf(cover).ToString() & "-ready")
            Dim made = page_.OutputForTest
            Wait(page_.HideNow())
            Check("made " & Path.GetFileName(made), File.Exists(made))
            Picture(f, "media-" & KindOf(cover).ToString() & "-done")
            page_.ShowMode(1)
            page_.ChooseFrom(made)
            page_.FillForTest(pw, 0)
            Dim target = page_.TargetForTest
            Wait(page_.RevealNow())
            Check("revealed from " & Path.GetFileName(made), File.Exists(Path.Combine(target, "secret.pdf")) AndAlso File.ReadAllBytes(Path.Combine(target, "secret.pdf")).AsSpan().SequenceEqual(File.ReadAllBytes(secret)))
        Next
        Check("no leftovers of sound", Directory.GetFiles(work, "*.part").Length = 0)
        f.Close()
        f.Dispose()
    End Sub

    ''' <summary>The other half of CrashTest: opens a drive and waits to be killed. It must not use the drive itself: Windows
    ''' cannot end a program that is waiting for its own drive.</summary>
    Public Function Hold(folder As String, letter As String, flag As String) As Integer
        AppSettings.DataFolder = Path.Combine(Path.GetDirectoryName(flag), "hold")
        Using m As New MountedVault(VaultStore.Open(folder, "δοκιμή δίσκου 1"), letter)
            File.WriteAllText(flag, "ready")
            Threading.Thread.Sleep(120000)
        End Using
        Return 0
    End Function

    Private Const QueryEndSession As Integer = &H11
    <Runtime.InteropServices.DllImport("user32.dll")>
    Private Function SendMessage(hWnd As IntPtr, message As Integer, w As IntPtr, l As IntPtr) As IntPtr
    End Function

    ''' <summary>What happens to files in an open vault when the app is killed, and when Windows shuts down.</summary>
    Private Sub CrashTest(work As String)
        Dim v = Path.Combine(work, "crash"), pw = "δοκιμή δίσκου 1", flag = Path.Combine(work, "flag.txt"), letter = MountedVault.FreeLetters()(0)
        VaultStore.Create(v, pw)
        Using p = Process.Start(New ProcessStartInfo(Environment.ProcessPath, {"--selftest-hold", v, letter, flag}))
            Dim w = Stopwatch.StartNew()
            While Not File.Exists(flag) AndAlso w.Elapsed.TotalSeconds < 90 AndAlso Not p.HasExited
                Threading.Thread.Sleep(200)
            End While
            Check("other copy has the drive", File.Exists(flag))
            Dim d = letter & ":\"
            File.WriteAllBytes(d & "closed.bin", Enumerable.Repeat(CByte(77), 9_000_001).ToArray())
            For i = 0 To 99
                File.WriteAllText(d & "small" & i & ".txt", "file " & i)
            Next
            Threading.Thread.Sleep(8000)
            Dim half As New FileStream(d & "half.bin", FileMode.Create)
            half.Write(New Byte(3_000_000) {})
            half.Flush()
            p.Kill()
            Check("killed: the program really ends", p.WaitForExit(20000))
            Try
                half.Dispose()
            Catch ex As IOException
                ' the drive is gone under it, as for any program
            End Try
        End Using
        Threading.Thread.Sleep(1500)
        Check("killed: the drive is gone, so the files are locked", Not Directory.Exists(letter & ":\"))
        Using s = VaultStore.Open(v, pw)
            Dim n = s.Find("\closed.bin"), b(9_000_000) As Byte
            Check("killed: the vault opens undamaged", Not s.Damaged)
            Check("killed: finished files are complete", n IsNot Nothing AndAlso s.Read(n, 0, b, 0, b.Length) = 9_000_001 AndAlso b.All(Function(x) x = 77) AndAlso
                  Enumerable.Range(0, 100).All(Function(i) If(s.Find("\small" & i & ".txt")?.Size, 0L) > 0))
            _lines.Add($"      the file that was still being written has {s.Find("\half.bin")?.Size} of 3000001 bytes")
        End Using

        Dim f As New MainForm()
        f.Show()
        Session.Add(v, New MountedVault(VaultStore.Open(v, pw), letter))
        File.WriteAllText(letter & ":\last.txt", "just before shutdown")
        SendMessage(f.Handle, QueryEndSession, IntPtr.Zero, IntPtr.Zero)
        Check("Windows shuts down: the vault locks itself", Session.Count = 0 AndAlso Not Directory.Exists(letter & ":\"))
        f.Dispose()
        Using s = VaultStore.Open(v, pw)
            Check("Windows shuts down: the last file is there", If(s.Find("\last.txt")?.Size, 0L) = 20)
        End Using
    End Sub

    <Runtime.InteropServices.DllImport("user32.dll")>
    Private Sub keybd_event(key As Byte, scan As Byte, flags As Integer, extra As IntPtr)
    End Sub

    ''' <summary>A .sec folder as a drive, the lock key pressed for real, and the entry for starting with Windows.</summary>
    Private Sub WindowsTest(work As String)
        Dim sec = Path.Combine(work, "phone.sec"), files = SecSamples(), letter = MountedVault.FreeLetters()(0), d = letter & ":\"
        MakeSec(sec, "12345678", files)
        Lang.Init("en")
        Theme.Init(1)
        AskDialog.AutoAnswer = Function(q) True
        Dim before = Startup.IsOn()
        Startup.Turn(True)
        Check("starts with Windows", Startup.IsOn())
        Dim f As New MainForm(startHidden:=True)
        f.Visible = True                    ' as Application.Run does
        Application.DoEvents()
        Check("starts next to the clock, without a window", Not f.Visible AndAlso f.IsHandleCreated)
        SendMessage(f.Handle, Program.ShowMessage, IntPtr.Zero, IntPtr.Zero)
        Check("a second start shows the window", f.Visible)
        Session.Add(sec, New MountedVault(New SecFolder(sec, "12345678"), letter))
        Check(".sec as a drive: names", String.Join("|", Directory.GetFiles(d).Select(Function(x) Path.GetFileName(x)).OrderBy(Function(x) x)) = "Photo 1.jpg|Text 1.txt|Video 1.mp4", String.Join("|", Directory.GetFiles(d)))
        Check(".sec as a drive: contents", File.ReadAllBytes(d & "Video 1.mp4").AsSpan().SequenceEqual(files(0)) AndAlso File.ReadAllBytes(d & "Photo 1.jpg").AsSpan().SequenceEqual(files(1)))
        For Each change In {Sub() File.WriteAllText(d & "x.txt", "x"), Sub() File.Delete(d & "Text 1.txt"), Sub() File.Move(d & "Text 1.txt", d & "b.txt")}
            Dim refused = False
            Try
                change()
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                refused = True
            End Try
            Check(".sec as a drive: refuses changes", refused)
        Next
        Check("lock key is free", LockKey.Works)
        For Each k In {&H11, &H12, &H4C}
            keybd_event(CByte(k), 0, 0, IntPtr.Zero)
        Next
        For Each k In {&H4C, &H12, &H11}
            keybd_event(CByte(k), 0, 2, IntPtr.Zero)
        Next
        Dim w = Stopwatch.StartNew()
        While Session.Count > 0 AndAlso w.Elapsed.TotalSeconds < 10
            Application.DoEvents()
            Threading.Thread.Sleep(20)
        End While
        Check("Ctrl+Alt+L locks everything", Session.Count = 0 AndAlso Not Directory.Exists(d))
        If Session.Count > 0 Then Session.LockAll(Nothing, False, True)
        f.Close()
        Check("closing keeps it next to the clock", Not f.IsDisposed AndAlso Not f.Visible)
        Startup.Turn(before)
        Check("does not start with Windows any more", Startup.IsOn() = before)
        f.Close()
        Check("closing now ends it", f.IsDisposed)
        f.Dispose()

        ' portable: everything moves next to the exe and back, nothing is left behind
        Dim testFolder = AppSettings.DataFolder
        AppSettings.Current.Save()
        Try
            AppSettings.SetPortable(True)
            Check("portable: settings next to the app", AppSettings.IsPortable AndAlso File.Exists(Path.Combine(AppSettings.PortableFolder, "settings.json")) AndAlso
                  Not File.Exists(Path.Combine(testFolder, "settings.json")))
            AppSettings.SetPortable(False)
            Check("portable: back on the PC", Not AppSettings.IsPortable AndAlso Not Directory.Exists(AppSettings.PortableFolder) AndAlso File.Exists(Path.Combine(AppSettings.DataFolder, "settings.json")))
            File.Delete(Path.Combine(AppSettings.DataFolder, "settings.json"))
        Catch ex As Exception
            Check("portable", False, ex.ToString())
        Finally
            If AppSettings.IsPortable Then File.Delete(AppSettings.PortableMarker)
            AppSettings.DataFolder = testFolder
        End Try
        UpdateTest()
    End Sub

    ''' <summary>The newest release: found, downloaded and checked, but not installed.</summary>
    Private Sub UpdateTest()
        Dim job = Updater.GetLatestAsync()
        Try
            Wait(job)
        Catch ex As Exception
            _lines.Add("      no release to test the update with yet: " & ex.Message)
            Return
        End Try
        Dim info = job.Result
        Check("update: the release has the zip and the checksums", info.ZipUrl <> "" AndAlso info.SumsUrl <> "", info.Version.ToString())
        Dim got = Updater.DownloadAsync(info, Nothing)
        Wait(got)
        Check("update: downloaded and checked", File.Exists(Path.Combine(got.Result, "BitBunker.exe.new")) AndAlso File.Exists(Path.Combine(got.Result, "winfsp-msil.dll.new")))
        Directory.Delete(got.Result, True)
    End Sub

    ''' <summary>A real drive letter, used through Windows like any program would.</summary>
    Private Sub DriveTest(work As String)
        If Not DriveSupport.IsReady() Then
            Wait(DriveSupport.InstallAsync(Nothing, Threading.CancellationToken.None))
            Check("driver installer is kept in tools", Directory.GetFiles(DriveSupport.ToolsFolder(), "winfsp-*.msi").Length = 1)
        End If
        Check("WinFsp found", DriveSupport.IsReady())
        Dim v = Path.Combine(work, "vault"), pw = "δοκιμή δίσκου 1", letter = MountedVault.FreeLetters()(0)
        VaultStore.Create(v, pw)
        Dim data = RandomNumberGenerator.GetBytes(20_000_003), d = letter & ":\"
        Using m As New MountedVault(VaultStore.Open(v, pw), letter)
            Check("drive is there", Directory.Exists(d))
            Shell.OpenFolder(d)
            Dim shown = "", limit = Stopwatch.StartNew(), wanted = "file:///" & d.Replace("\", "/")
            While Not shown.Contains(wanted) AndAlso limit.Elapsed.TotalSeconds < 40
                Threading.Thread.Sleep(500)
                shown = ExplorerWindows()
            End While
            Check("Explorer shows the drive itself", shown.Contains(wanted), "[" & shown & "]")
            Directory.CreateDirectory(d & "Φάκελος\μέσα")
            File.WriteAllBytes(d & "Φάκελος\big.bin", data)
            Check("reads back", File.ReadAllBytes(d & "Φάκελος\big.bin").AsSpan().SequenceEqual(data))
            File.WriteAllText(d & "a.txt", "ένα")
            File.AppendAllText(d & "a.txt", " δύο")
            Check("append", File.ReadAllText(d & "a.txt") = "ένα δύο")
            Using fs As New FileStream(d & "a.txt", FileMode.Open)
                fs.SetLength(2)
                fs.Seek(100_000, SeekOrigin.Begin)
                fs.WriteByte(7)
            End Using
            Dim cut = File.ReadAllBytes(d & "a.txt")
            Check("truncate and gap", cut.Length = 100_001 AndAlso cut(100_000) = 7 AndAlso cut.Skip(2).Take(99_998).All(Function(x) x = 0))
            File.Copy(d & "Φάκελος\big.bin", d & "copy.bin")
            File.Move(d & "copy.bin", d & "Φάκελος\μέσα\moved.bin")
            File.WriteAllText(d & "new.txt", "new")
            File.Replace(d & "new.txt", d & "a.txt", Nothing)
            Check("replace", File.ReadAllText(d & "a.txt") = "new" AndAlso Not File.Exists(d & "new.txt"))
            Directory.Move(d & "Φάκελος", d & "Άλλο")
            Check("folder rename", File.Exists(d & "Άλλο\μέσα\moved.bin") AndAlso File.Exists(d & "άλλο\BIG.BIN"))
            For i = 0 To 499
                File.WriteAllText(d & "Άλλο\n" & i & ".txt", i.ToString())
            Next
            Check("many files listed", Directory.GetFiles(d & "Άλλο", "n*.txt").Length = 500)
            For i = 0 To 499 Step 2
                File.Delete(d & "Άλλο\n" & i & ".txt")
            Next
            Check("deleted", Directory.GetFiles(d & "Άλλο", "n*.txt").Length = 250)
            Dim when_ = New DateTime(2020, 5, 6, 7, 8, 10, DateTimeKind.Utc)
            File.SetLastWriteTimeUtc(d & "a.txt", when_)
            File.SetAttributes(d & "a.txt", FileAttributes.Hidden)
            Check("times and attributes", File.GetLastWriteTimeUtc(d & "a.txt") = when_ AndAlso File.GetAttributes(d & "a.txt").HasFlag(FileAttributes.Hidden))
            Try
                Directory.Delete(d & "Άλλο", False)
                Check("full folder is not deleted", False)
            Catch ex As IOException
                Check("full folder is not deleted", True)
            End Try
            Dim w = Stopwatch.StartNew(), piece = RandomNumberGenerator.GetBytes(4 << 20)
            Using fs As New FileStream(d & "speed.bin", FileMode.Create)
                For i = 1 To 64
                    fs.Write(piece, 0, piece.Length)
                Next
                fs.Flush(True)
            End Using
            _lines.Add($"      write {256 / w.Elapsed.TotalSeconds:0} MB/s")
            File.Delete(d & "speed.bin")
            Dim info As New DriveInfo(letter)
            Check("label and free space", info.VolumeLabel = "vault" AndAlso info.AvailableFreeSpace > 0, info.VolumeLabel)
        End Using
        Check("drive is gone", Not Directory.Exists(d))
        Using m As New MountedVault(VaultStore.Open(v, pw, True), letter)
            Check("after reopening", File.ReadAllBytes(d & "Άλλο\big.bin").AsSpan().SequenceEqual(data) AndAlso Directory.GetFiles(d & "Άλλο", "n*.txt").Length = 250)
            Try
                File.WriteAllText(d & "x.txt", "x")
                Check("read-only drive refuses changes", False)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                Check("read-only drive refuses changes", True)
            End Try
        End Using
    End Sub
End Module
