Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports Xunit

Public Class SecFolderTests
    Private Const Pw As String = "κωδικός 12"

    ''' <summary>Written apart from the app's own code: one counter block at a time.</summary>
    Private Shared Function Ctr(key As Byte(), iv As Byte(), data As Byte()) As Byte()
        Dim c = New System.Numerics.BigInteger(iv, isUnsigned:=True, isBigEndian:=True), result = CType(data.Clone(), Byte())
        Using a = Aes.Create()
            a.Key = key
            For b = 0 To (data.Length - 1) \ 16
                Dim raw = ((c + b) Mod System.Numerics.BigInteger.Pow(2, 128)).ToByteArray(isUnsigned:=True, isBigEndian:=True), block(15) As Byte
                raw.CopyTo(block, 16 - raw.Length)
                Dim pad = a.EncryptEcb(block, PaddingMode.None)
                For i = b * 16 To Math.Min(data.Length, b * 16 + 16) - 1
                    result(i) = data(i) Xor pad(i Mod 16)
                Next
            Next
        End Using
        Return result
    End Function

    Private Shared Function Encode(b As Byte()) As String
        Return Convert.ToBase64String(b).TrimEnd("="c).Replace("+"c, "-"c).Replace("/"c, "_"c)
    End Function

    ''' <summary>older = known check and readable names; otherwise like the newer ones, with random check and names.</summary>
    Private Shared Sub Make(folder As String, files As Dictionary(Of String, Byte()), older As Boolean, Optional legacyKey As Boolean = False, Optional iv As Byte() = Nothing)
        Dim salt = RandomNumberGenerator.GetBytes(16), containerIv = If(iv, RandomNumberGenerator.GetBytes(16))
        Dim key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Pw), salt, If(legacyKey, 1024, 100001), If(legacyKey, HashAlgorithmName.SHA1, HashAlgorithmName.SHA256), 32)
        Dim names As New Dictionary(Of String, String)
        Dim hide = Function(part As String, path_ As String) As String
                       If Not names.ContainsKey(path_) Then names(path_) = Encode(If(older, Ctr(key, containerIv, Encoding.UTF8.GetBytes(part)), RandomNumberGenerator.GetBytes(16 + Encoding.UTF8.GetByteCount(part))))
                       Return names(path_)
                   End Function
        Dim day = New DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        For Each f In files.Append(KeyValuePair.Create(".key", New Byte() {}))
            Dim parts = f.Key.Split("/"c), target = folder
            For i = 0 To parts.Length - 1
                target = Path.Combine(target, hide(parts(i), String.Join("/", parts.Take(i + 1))))
            Next
            Directory.CreateDirectory(Path.GetDirectoryName(target))
            Dim mine = If(older, containerIv, RandomNumberGenerator.GetBytes(16))
            Dim check = If(older, Ctr(key, mine, {&H4, &HA, &HFE, &H37}), RandomNumberGenerator.GetBytes(4))
            File.WriteAllBytes(target, salt.Concat(mine).Concat(check).Concat(Ctr(key, mine, f.Value)).ToArray())
            File.SetLastWriteTimeUtc(target, day)
            day = day.AddDays(1)
        Next
    End Sub

    Private Shared Function Samples() As Dictionary(Of String, Byte())
        Dim mp4 = New Byte() {0, 0, 0, 24}.Concat(Encoding.ASCII.GetBytes("ftypmp42")).Concat(RandomNumberGenerator.GetBytes(150_003)).ToArray()
        Dim jpg = New Byte() {255, 216, 255, 224}.Concat(RandomNumberGenerator.GetBytes(33_333)).ToArray()
        Return New Dictionary(Of String, Byte()) From {{"Ταινία.mp4", mp4}, {"Φωτο/α:β.jpg", jpg}, {"Φωτο/μέσα/σημείωση.txt", Encoding.UTF8.GetBytes("Καλημέρα, αυτό είναι ένα κείμενο.")}, {"b.mp4", mp4}}
    End Function

    Private Shared Function All(s As FileStore, path_ As String) As Byte()
        Dim n = s.Find(path_)
        Assert.NotNull(n)
        Dim b(CInt(n.Size) - 1) As Byte
        Assert.Equal(b.Length, s.Read(n, 0, b, 0, b.Length))
        Return b
    End Function

    <Theory> <InlineData(True)> <InlineData(False)>
    Public Sub OlderFoldersKeepTheirNames(legacyKey As Boolean)
        Using t As New TempDir()
            Dim files = Samples()
            Make(t.P("x.sec"), files, True, legacyKey)
            Assert.True(SecFolder.IsSecFolder(t.P("x.sec")))
            Using s As New SecFolder(t.P("x.sec"), Pw)
                Assert.True(s.NamesKnown)
                Assert.Equal({"b.mp4", "Ταινία.mp4", "Φωτο"}, s.List(s.Root).Select(Function(n) n.Name))
                Assert.Equal(files("Ταινία.mp4"), All(s, "\Ταινία.mp4"))
                Assert.Equal(files("Φωτο/α:β.jpg"), All(s, "\Φωτο\α_β.jpg"))
                Assert.Equal(files("Φωτο/μέσα/σημείωση.txt"), All(s, "\Φωτο\μέσα\σημείωση.txt"))
            End Using
        End Using
    End Sub

    <Fact> Public Sub NewerFoldersGetNamesByContents()
        Using t As New TempDir()
            Lang.Init("en")
            Dim files = Samples()
            Make(t.P("x"), files, False)
            File.WriteAllText(t.P("x", "desktop.ini"), "not part of it, but long enough to be looked at")
            Using s As New SecFolder(t.P("x"), Pw)
                Assert.False(s.NamesKnown) : Assert.Equal(1, s.Skipped)
                Assert.Equal({"Folder 1", "Video 1.mp4", "Video 2.mp4"}, s.List(s.Root).Select(Function(e) e.Name))
                Assert.Equal(files("Ταινία.mp4"), All(s, "\Video 1.mp4"))
                Assert.Equal(files("Φωτο/α:β.jpg"), All(s, "\Folder 1\Photo 1.jpg"))
                Assert.Equal(files("Φωτο/μέσα/σημείωση.txt"), All(s, "\Folder 1\Folder 1\Text 1.txt"))
                Assert.Equal((4, 2), (s.Totals().Files, s.Totals().Folders))
                ' reading from anywhere, also in the middle of a block
                Dim n = s.Find("\Video 1.mp4"), whole = files("Ταινία.mp4"), rnd As New Random(3)
                For k = 1 To 300
                    Dim at = rnd.Next(whole.Length), b(rnd.Next(1, 70_000)) As Byte
                    Dim got = s.Read(n, at, b, 1, b.Length - 1)
                    Assert.Equal(Math.Min(b.Length - 1, whole.Length - at), got)
                    Assert.True(b.AsSpan(1, got).SequenceEqual(whole.AsSpan(at, got)))
                Next
                Assert.Throws(Of UnauthorizedAccessException)(Sub() s.CreateNode("\a", False))
                Assert.Throws(Of UnauthorizedAccessException)(Sub() s.DeleteTree(n))
                Assert.Throws(Of UnauthorizedAccessException)(Sub() s.Write(n, 0, {1}, 0, 1))
            End Using
        End Using
    End Sub

    ''' <summary>A backup without the small key file, in a folder without ".sec", with many photos: each alone is not sure enough.</summary>
    <Fact> Public Sub ManyPhotosWithoutTheKeyFile()
        Using t As New TempDir()
            Lang.Init("en")
            Dim files As New Dictionary(Of String, Byte())
            For i = 1 To 300
                files("p" & i & ".jpg") = New Byte() {255, 216, 255, 224}.Concat(RandomNumberGenerator.GetBytes(2000 + i)).ToArray()
            Next
            Make(t.P("pages"), files, False)
            For Each f In Directory.GetFiles(t.P("pages")).Where(Function(x) New FileInfo(x).Length = 36)
                File.Delete(f)
            Next
            Assert.True(SecFolder.IsSecFolder(t.P("pages")))
            Using s As New SecFolder(t.P("pages"), Pw)
                Assert.Equal(300, s.Totals().Files)
                Assert.Equal(files("p1.jpg"), All(s, "\Photo 1.jpg"))
            End Using
            Assert.Throws(Of CryptographicException)(Sub()
                                                         Dim s As New SecFolder(t.P("pages"), "κωδικός 13")
                                                     End Sub)
        End Using
    End Sub

    <Fact> Public Sub TheCounterRunsOver()
        Using t As New TempDir()
            Dim files = Samples(), iv = Enumerable.Repeat(CByte(255), 16).ToArray()
            iv(15) = 200
            Make(t.P("x"), files, True, iv:=iv)
            Using s As New SecFolder(t.P("x"), Pw)
                Assert.Equal(files("Ταινία.mp4"), All(s, "\Ταινία.mp4"))
                Dim b(99) As Byte
                s.Read(s.Find("\Ταινία.mp4"), 100_005, b, 0, 100)
                Assert.True(b.AsSpan().SequenceEqual(files("Ταινία.mp4").AsSpan(100_005, 100)))
            End Using
        End Using
    End Sub

    <Fact> Public Sub WrongPasswordAndOtherFolders()
        Using t As New TempDir()
            Make(t.P("old"), Samples(), True)
            Make(t.P("new"), Samples(), False)
            For Each name In {"old", "new"}
                For Each bad In {"κωδικός 13", "x", "12345678"}
                    Assert.Throws(Of CryptographicException)(Sub()
                                                                 Dim s As New SecFolder(t.P(name), bad)
                                                             End Sub)
                Next
            Next
            ' a folder that only has the name, and one whose files look right but have different salts
            Directory.CreateDirectory(t.P("empty.sec"))
            Assert.True(SecFolder.IsSecFolder(t.P("empty.sec")))
            Assert.Throws(Of VaultException)(Sub()
                                                  Dim s As New SecFolder(t.P("empty.sec"), "12345678")
                                              End Sub)
            Directory.CreateDirectory(t.P("mixed"))
            File.WriteAllBytes(t.P("mixed", "QUJDREVGR0hJSktMTU5PUA"), RandomNumberGenerator.GetBytes(100))
            File.WriteAllBytes(t.P("mixed", "UVJTVFVWV1hZWltcXV5fYA"), RandomNumberGenerator.GetBytes(100))
            Assert.False(SecFolder.IsSecFolder(t.P("mixed")))
            ' a BitBunker vault with one file has file names that look alike, but it is not one
            VaultStore.Create(t.P("vault"), Pw)
            Using v = VaultStore.Open(t.P("vault"), Pw)
                Dim n = v.CreateNode("\a", False)
                v.Write(n, 0, New Byte(99) {}, 0, 100)
            End Using
            Assert.False(SecFolder.IsSecFolder(t.P("vault")))
            Directory.CreateDirectory(t.P("plain"))
            File.WriteAllBytes(t.P("plain", "photo.jpg"), New Byte(35) {})
            Assert.False(SecFolder.IsSecFolder(t.P("plain")))
            Assert.False(SecFolder.IsSecFolder(t.P("missing")))
        End Using
    End Sub

    <Fact> Public Sub CopiesStraightIntoAVault()
        Using t As New TempDir()
            Lang.Init("en")
            Dim files = Samples()
            Make(t.P("x"), files, False)
            VaultStore.Create(t.P("v"), "main password")
            Using s As New SecFolder(t.P("x"), Pw), v = VaultStore.Open(t.P("v"), "main password")
                Dim target = v.CreateNode("\x", True)
                For Each n In s.List(s.Root)
                    v.ImportFrom(s, n, target, Nothing, CancellationToken.None)
                Next
                Assert.Equal(files("Ταινία.mp4"), All(v, "\x\Video 1.mp4"))
                Assert.Equal(files("Φωτο/μέσα/σημείωση.txt"), All(v, "\x\Folder 1\Folder 1\Text 1.txt"))
                Assert.Equal(s.Find("\Video 1.mp4").Modified, v.Find("\x\Video 1.mp4").Modified)
                Assert.Equal(0, s.OpenFiles)
                ' stopped halfway: no half file stays
                Using c As New CancellationTokenSource()
                    c.Cancel()
                    Assert.Throws(Of OperationCanceledException)(Sub() v.ImportFrom(s, s.Find("\Video 1.mp4"), v.Root, Nothing, c.Token))
                End Using
                Assert.Null(v.Find("\Video 1.mp4"))
            End Using
        End Using
    End Sub

    <Fact> Public Sub KnowsKindsOfFiles()
        Lang.Init("en")
        Dim ending = Function(b As Byte()) FileKind.Look(b, Function() Encoding.ASCII.GetBytes("PK word/document.xml")).Ending
        Assert.Equal(".docx", ending(New Byte() {&H50, &H4B, 3, 4, 0, 0}))
        Assert.Equal(".pdf", ending(Encoding.ASCII.GetBytes("%PDF-1.7 ...")))
        Assert.Equal(".heic", ending(New Byte() {0, 0, 0, 24}.Concat(Encoding.ASCII.GetBytes("ftypheic")).ToArray()))
        Assert.Equal(".html", ending(Encoding.UTF8.GetBytes("<!DOCTYPE html><p>γειά")))
        Assert.Equal("", ending({}))
        ' a letter cut in two at the end of the first 4 KB is still text
        Assert.Equal(".txt", ending(Encoding.UTF8.GetBytes("a" & New String("α"c, 3000)).Take(4096).ToArray()))
        ' random data is not taken for something with any certainty
        Dim sure = Enumerable.Range(0, 20_000).Where(Function(i) FileKind.Look(RandomNumberGenerator.GetBytes(64), Function() New Byte() {}).Bits >= 24).Count()
        Assert.Equal(0, sure)
    End Sub
End Class
