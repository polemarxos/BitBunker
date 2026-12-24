Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Threading
Imports Xunit

Public Class TempDir
    Implements IDisposable
    Public ReadOnly Root As String = Directory.CreateTempSubdirectory("kiv").FullName
    Public Function P(ParamArray parts As String()) As String
        Return Path.Combine(Root, Path.Combine(parts))
    End Function
    Public Sub Dispose() Implements IDisposable.Dispose
        Directory.Delete(Root, True)
    End Sub
    Public Shared Function Snap(d As String) As String
        Return String.Join("|", Directory.GetFileSystemEntries(d, "*", SearchOption.AllDirectories).OrderBy(Function(x) x, StringComparer.Ordinal).
            Select(Function(f) Path.GetRelativePath(d, f) & ":" & If(File.Exists(f), Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) & File.GetLastWriteTimeUtc(f).ToString("s"), "dir")))
    End Function
    Public Function Sample() As String
        Directory.CreateDirectory(P("src", "Κενός")) : Directory.CreateDirectory(P("src", "Υπο", "βαθιά"))
        File.WriteAllText(P("src", "Σημειώσεις μου.txt"), "γειά") : File.WriteAllBytes(P("src", "empty"), {})
        File.WriteAllBytes(P("src", "Υπο", "βαθιά", "big.bin"), RandomNumberGenerator.GetBytes(3_500_001))
        File.WriteAllText(P("src", New String("α"c, 100) & ".txt"), "long name")
        Return P("src")
    End Function
End Class

Public Class FolderCryptoTests
    Private Const Pw As String = "Κωδικός1"

    <Fact> Public Sub RoundTrip()
        Using t As New TempDir()
            Dim s = t.Sample()
            Dim r = EncryptFolder(s, t.P("a.vault"), Pw)
            Assert.Equal(4, r.Files) : Assert.Equal(3, r.Folders)
            DecryptFolder(t.P("a.vault"), t.P("out"), Pw)
            Assert.Equal(TempDir.Snap(s), TempDir.Snap(t.P("out")))
            Assert.True(LooksLikeVault(t.P("a.vault")))
        End Using
    End Sub

    ''' <summary>The guess used for "does it fit in the photo" is never too small and not far off.</summary>
    <Fact> Public Sub EstimateIsClose()
        Using t As New TempDir()
            Dim s = t.Sample()
            For Each source In {s, t.P("src", "Υπο", "βαθιά", "big.bin"), t.P("src", "empty"), t.P("src", "Κενός")}
                Dim c = ScanAny(source), v = t.P(Guid.NewGuid().ToString("N"))
                EncryptFolder(source, v, Pw, contents:=c)
                Dim real = New FileInfo(v).Length
                Assert.InRange(Estimate(c), real, real + 4000 * (c.Entries.Count + 1))
            Next
        End Using
    End Sub

    <Fact> Public Sub EmptyFolder()
        Using t As New TempDir()
            Directory.CreateDirectory(t.P("e"))
            EncryptFolder(t.P("e"), t.P("e.vault"), Pw) : DecryptFolder(t.P("e.vault"), t.P("e2"), Pw)
            Assert.Empty(Directory.GetFileSystemEntries(t.P("e2")))
        End Using
    End Sub

    <Fact> Public Sub DamageIsFoundAndNothingIsLeft()
        Using t As New TempDir()
            EncryptFolder(t.Sample(), t.P("a.vault"), Pw)
            Dim raw = File.ReadAllBytes(t.P("a.vault"))
            Dim flipped = CType(raw.Clone(), Byte()) : flipped(2_000_000) = flipped(2_000_000) Xor CByte(1)
            Dim variants = {flipped, raw.Take(raw.Length - 100).ToArray(), raw.Take(41 + 2 * (1048576 + 20)).ToArray(), raw.Concat(New Byte(9) {}).ToArray(), raw.Take(41).ToArray()}
            For Each v In variants
                File.WriteAllBytes(t.P("b.vault"), v)
                Assert.ThrowsAny(Of CryptographicException)(Sub() DecryptFolder(t.P("b.vault"), t.P("z"), Pw))
                Assert.False(Directory.Exists(t.P("z")))
            Next
            Assert.ThrowsAny(Of CryptographicException)(Sub() DecryptFolder(t.P("a.vault"), t.P("z"), "άλλος"))
            Assert.Empty(Directory.GetFileSystemEntries(t.Root, "*.part"))
        End Using
    End Sub

    <Fact> Public Sub RefusesBadTargets()
        Using t As New TempDir()
            Dim s = t.Sample()
            Assert.Throws(Of ArgumentException)(Sub() EncryptFolder(s, Path.Combine(s, "q.vault"), Pw))
            File.WriteAllText(t.P("a.vault"), "mine")
            Assert.Throws(Of IOException)(Sub() EncryptFolder(s, t.P("a.vault"), Pw))
            Assert.Equal("mine", File.ReadAllText(t.P("a.vault")))
            Assert.Throws(Of OperationCanceledException)(Sub() EncryptFolder(s, t.P("c.vault"), Pw, token:=New CancellationToken(True)))
            Assert.False(File.Exists(t.P("c.vault")))
        End Using
    End Sub

    <Fact> Public Sub LinksAreSkippedNotFollowed()
        Using t As New TempDir()
            Dim s = t.Sample()
            Directory.CreateDirectory(t.P("outside")) : File.WriteAllText(t.P("outside", "keep.txt"), "keep")
            Directory.CreateSymbolicLink(t.P("src", "link"), t.P("outside"))
            Dim r = EncryptFolder(s, t.P("a.vault"), Pw)
            Assert.Equal({"link"}, r.Skipped)
            DecryptFolder(t.P("a.vault"), t.P("out"), Pw)
            Assert.False(Directory.Exists(t.P("out", "link")))
            FolderCrypto.DeleteTree(s)
            Assert.False(Directory.Exists(s)) : Assert.True(File.Exists(t.P("outside", "keep.txt")))
        End Using
    End Sub

    <Fact> Public Sub ScanNoticesChanges()
        Using t As New TempDir()
            Dim s = t.Sample(), a = Scan(s)
            Assert.True(a.SameAs(Scan(s)))
            File.AppendAllText(t.P("src", "empty"), "x")
            Assert.False(a.SameAs(Scan(s)))
        End Using
    End Sub

    <Fact> Public Sub StrengthGrows()
        Assert.Equal(0, Passwords.Strength("abc"))
        Assert.Equal(1, Passwords.Strength("aaaaaaaaaaaaaaaa"))
        Assert.Equal(1, Passwords.Strength("12345678"))
        Assert.Equal(4, Passwords.Strength("Kq7#mZ2!xR9$wT4p"))
    End Sub
End Class
