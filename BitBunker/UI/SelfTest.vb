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
        If Not ok Then _bad += 1
    End Sub

    Private Sub Wait(job As Task)
        Dim w = Stopwatch.StartNew()
        While Not job.IsCompleted AndAlso w.Elapsed.TotalMinutes < 3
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
        Dim lock_ = DirectCast(f.PageAt(0), LockPage), unlock_ = DirectCast(f.PageAt(1), UnlockPage), vaults_ = DirectCast(f.PageAt(2), VaultsPage)

        Picture(f, tag & "1-lock-empty")
        Wait(lock_.Go())
        lock_.FillForTest(src, "short", "short", False)
        Wait(lock_.Go())
        Check(tag & "short password refused", Not File.Exists(src & ".vault"))
        lock_.FillForTest(src, pw, pw & "x", False)
        Wait(lock_.Go())
        Check(tag & "different passwords refused", Not File.Exists(src & ".vault"))
        lock_.FillForTest(src, pw, pw, True)
        lock_.AutoScrollPosition = Point.Empty
        Picture(f, tag & "2-lock-filled")
        reply = False
        Wait(lock_.Go())
        Check(tag & "No = nothing happens", Not File.Exists(src & ".vault") AndAlso Directory.Exists(src))
        reply = True
        Wait(lock_.Go())
        Check(tag & "locked and original deleted", File.Exists(src & ".vault") AndAlso Not Directory.Exists(src))
        Picture(f, tag & "3-lock-done")

        f.Go(1)
        unlock_.FillForTest(src & ".vault", "wrong password")
        Wait(unlock_.Go(False))
        Check(tag & "wrong password", Not Directory.Exists(src))
        Picture(f, tag & "4-unlock-wrong")
        unlock_.FillForTest(src & ".vault", pw)
        Wait(unlock_.Go(True))
        Check(tag & "check writes nothing", Not Directory.Exists(src))
        Wait(unlock_.Go(False))
        Check(tag & "unlocked", File.Exists(Path.Combine(src, "Φωτογραφίες", "Καλοκαίρι.jpg")) AndAlso File.ReadAllText(Path.Combine(src, "Σημειώσεις.txt")) = "γειά σου")
        Picture(f, tag & "5-unlock-done")

        f.Go(2)
        Picture(f, tag & "6-drives-empty")
        Dim v = Path.Combine(root, If(language_ = "el", "Το χρηματοκιβώτιό μου", "My safe")), v2 = Path.Combine(root, "Backup 2026")
        VaultStore.Create(v, pw)
        VaultStore.Create(v2, pw)
        vaults_.AddExisting(v)
        vaults_.AddExisting(v2)
        AppSettings.Current.Remember(Path.Combine(root, "USB"))
        VaultsPage.ReadyOverride = True
        f.Go(2)
        Session.Add(v, New MountedVault(VaultStore.Open(v, pw), ""))
        Picture(f, tag & "7-drives")

        Session.Browse(f, v)
        Dim b = Application.OpenForms.OfType(Of BrowseForm)().First()
        Wait(b.BringIn({src}))
        Wait(b.BringIn(Directory.GetFiles(src)))
        b.SelectAllForTest()
        Picture(b, tag & "8-browse")
        Dim out_ = Path.Combine(root, "out")
        Directory.CreateDirectory(out_)
        Wait(b.CopyOut(out_))
        Check(tag & "in and out of the vault", File.ReadAllBytes(Path.Combine(src, "Συμβόλαιο.pdf")).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(out_, "Συμβόλαιο.pdf"))) AndAlso
              File.Exists(Path.Combine(out_, Path.GetFileName(src), "Φωτογραφίες", "Καλοκαίρι.jpg")))
        Check(tag & "locks", Session.LockVault(f, v, ask:=True) AndAlso Session.Count = 0 AndAlso Not Application.OpenForms.OfType(Of BrowseForm)().Any())
        Using again = VaultStore.Open(v, pw)
            Check(tag & "files are there after locking", again.Totals().Files = 5, again.Totals().ToString())
        End Using

        HideTest(f, DirectCast(f.PageAt(3), HidePage), root, src, pw, tag)

        f.Go(4)
        Picture(f, tag & "9-settings")
        ' small window: everything must still be reachable by scrolling
        f.Size = f.MinimumSize
        For i = 0 To 4
            f.Go(i)
            Picture(f, tag & "small-" & i)
        Next

        For Each d In {CType(New PasswordDialog(Tr("Open {0}", "Backup 2026"), v2, Tr("Open"), Sub(x)
                                                                                                End Sub), DialogBase),
                       New NewPasswordDialog(Tr("Change password"), "Backup 2026", Tr("Change password"), True, Sub(x, y)
                                                                                                                End Sub),
                       New AskDialog(Tr("Delete the original afterwards?"), Tr("After the .vault file has been made and checked, this folder is deleted for good:") & vbLf & vbLf & src, Tr("Lock and delete"), Tr("Cancel"), True)}
            d.Show()
            Picture(d, tag & "dialog-" & d.GetType().Name)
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
        f.Go(3)
        Picture(f, tag & "a-hide-empty")
        Wait(page_.HideNow())
        Wait(page_.ChooseWhat(src))
        page_.ChooseCover(jpg)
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
        page_.ChooseCover(jpg)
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
        page_.ShowMode(0)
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
