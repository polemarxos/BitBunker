Imports System.IO
Imports System.Linq
Imports System.Threading
Imports Xunit

Public Class UpdateAndCheckTests
    <Fact> Public Sub Versions()
        Assert.Equal(New Version(1, 2, 3), UpdateLogic.ParseVersion("v1.2.3"))
        Assert.Equal(New Version(1, 10, 0), UpdateLogic.ParseVersion("BitBunker 1.10"))
        Assert.Equal(New Version(0, 0, 0), UpdateLogic.ParseVersion(Nothing))
        Assert.True(UpdateLogic.IsNewer(New Version(1, 0, 10), New Version(1, 0, 9)))
        Assert.False(UpdateLogic.IsNewer(New Version(1, 0, 0), New Version(1, 0, 0)))
    End Sub

    <Fact> Public Sub Checksums()
        Dim h = New String("a"c, 64), sums = "0000  other.zip" & vbCrLf & h.ToUpperInvariant() & " *BitBunker-win-x64.zip" & vbLf
        Assert.Equal(h, UpdateLogic.HashFromSums(sums, "BitBunker-win-x64.zip"))
        Assert.Equal("", UpdateLogic.HashFromSums(sums, "other.zip"))
        Assert.Equal("", UpdateLogic.HashFromSums("", "x"))
    End Sub

    <Fact> Public Sub CheckFindsDamagedFiles()
        Using t As New TempDir()
            VaultStore.Create(t.P("v"), "κωδικός 1")
            Using s = VaultStore.Open(t.P("v"), "κωδικός 1")
                s.CreateNode("\a", True)
                For Each name In {"\a\one.bin", "\two.bin", "\empty.bin"}
                    Dim n = s.CreateNode(name, False), data = If(name = "\empty.bin", New Byte() {}, Enumerable.Repeat(CByte(7), 200_000).ToArray())
                    s.OpenNode(n) : s.Write(n, 0, data, 0, data.Length) : s.CloseNode(n)
                Next
                Dim ok = s.Check(Nothing, CancellationToken.None)
                Assert.Equal(3, ok.Files) : Assert.Empty(ok.Bad)
            End Using
            ' one changed byte in the middle of a file
            Dim biggest = Directory.GetFiles(t.P("v", "data"), "*", SearchOption.AllDirectories).OrderByDescending(Function(f) New FileInfo(f).Length).First()
            Using fs As New FileStream(biggest, FileMode.Open)
                fs.Position = 100_000
                Dim b = fs.ReadByte()
                fs.Position = 100_000
                fs.WriteByte(CByte(b Xor 1))
            End Using
            Using s = VaultStore.Open(t.P("v"), "κωδικός 1", True)
                Dim found = s.Check(Nothing, CancellationToken.None)
                Assert.Equal(1, found.Bad.Count)
                Assert.Contains(found.Bad(0), {"\a\one.bin", "\two.bin"})
            End Using
        End Using
    End Sub
End Class
