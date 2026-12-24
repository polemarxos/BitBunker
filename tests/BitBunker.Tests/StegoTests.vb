Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Threading
Imports Xunit

Public Class StegoTests
    Private Const Pw As String = "Κωδικός1"

    <Theory> <InlineData(1)> <InlineData(777)> <InlineData(11210)>
    Public Sub Pixels(size As Integer)
        Dim cover = RandomNumberGenerator.GetBytes(300 * 100 * 3), s = CType(cover.Clone(), Byte()), data = RandomNumberGenerator.GetBytes(size)
        cover(0) = 0 : cover(1) = 255 : s(0) = 0 : s(1) = 255
        Assert.Equal(11210L, Capacity(300, 100))
        HideInSamples(s, data, Pw)
        Assert.True(cover.Zip(s, Function(a, b) Math.Abs(CInt(a) - b)).Max() <= 1)          ' nobody can see one step
        Assert.Equal(data, RevealFromSamples(s, Pw))
        Assert.Throws(Of NothingHiddenException)(Sub() RevealFromSamples(s, "άλλος κωδικός"))
        Assert.Throws(Of NothingHiddenException)(Sub() RevealFromSamples(cover, Pw))
    End Sub

    <Fact> Public Sub PixelsAreSpreadOverThePicture()
        Dim cover(400 * 300 * 3 - 1) As Byte : Array.Fill(cover, CByte(100))
        Dim s = CType(cover.Clone(), Byte())
        HideInSamples(s, RandomNumberGenerator.GetBytes(3000), Pw)
        Dim perPart = Enumerable.Range(0, 10).Select(Function(k) Enumerable.Range(k * 36000, 36000).Count(Function(i) s(i) <> 100)).ToArray()
        Assert.True(perPart.All(Function(c) c > 900 AndAlso c < 1700), String.Join(",", perPart))
    End Sub

    <Fact> Public Sub TooMuchIsRefused()
        Dim s = New Byte(9999) {}
        Assert.Throws(Of InvalidDataException)(Sub() HideInSamples(s, New Byte(4000) {}, Pw))
        Assert.True(s.All(Function(b) b = 0))
        Assert.Throws(Of NothingHiddenException)(Sub() RevealFromSamples(New Byte(10) {}, Pw))
    End Sub

    <Fact> Public Sub BehindAFile()
        Using t As New TempDir()
            Dim cover = RandomNumberGenerator.GetBytes(50_000), data = RandomNumberGenerator.GetBytes(2_500_003)
            File.WriteAllBytes(t.P("film.mp4"), cover) : File.WriteAllBytes(t.P("p"), data)
            HideBehind(t.P("film.mp4"), t.P("p"), t.P("new.mp4"), Pw)
            Dim made = File.ReadAllBytes(t.P("new.mp4"))
            Assert.True(made.AsSpan(0, cover.Length).SequenceEqual(cover))
            Assert.True(made.AsSpan().IndexOf(data.AsSpan(0, 16)) < 0)
            Assert.True(TryRevealBehind(t.P("new.mp4"), t.P("back"), Pw))
            Assert.Equal(data, File.ReadAllBytes(t.P("back")))
            Assert.False(TryRevealBehind(t.P("new.mp4"), t.P("x"), "άλλος κωδικός"))
            Assert.False(TryRevealBehind(t.P("film.mp4"), t.P("x"), Pw))
            Assert.False(File.Exists(t.P("x")))
        End Using
    End Sub

    <Fact> Public Sub ASingleFileCanBeLocked()
        Using t As New TempDir()
            t.Sample()
            Dim f = t.P("src", "Σημειώσεις μου.txt")
            Assert.Equal(1, EncryptFolder(f, t.P("one.vault"), Pw, contents:=ScanAny(f)).Files)
            DecryptFolder(t.P("one.vault"), t.P("out"), Pw)
            Assert.Equal("γειά", File.ReadAllText(t.P("out", "Σημειώσεις μου.txt")))
        End Using
    End Sub
End Class
