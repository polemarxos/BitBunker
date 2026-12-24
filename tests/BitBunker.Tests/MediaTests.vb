Imports System.Diagnostics
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports Xunit

''' <summary>Need ffmpeg on the PATH; where it is missing (GitHub's Windows PCs) the self-test of the app does the same with its own copy.</summary>
Public Class MediaTests
    Private Const Pw As String = "Κωδικός1"

    Private Shared Function Ready() As Boolean
        Media.Ffmpeg = If(Environment.GetEnvironmentVariable("PATH").Split(Path.PathSeparator).Select(Function(d) Path.Combine(d, If(OperatingSystem.IsWindows(), "ffmpeg.exe", "ffmpeg"))).FirstOrDefault(Function(f) File.Exists(f)), "")
        Return Media.Ffmpeg <> ""
    End Function

    Private Shared Function Run(ParamArray a As String()) As String
        Dim i As New ProcessStartInfo(Media.Ffmpeg) With {.RedirectStandardError = True, .RedirectStandardOutput = True}
        For Each x In {"-hide_banner", "-nostdin", "-y"}.Concat(a)
            i.ArgumentList.Add(x)
        Next
        Using p = Process.Start(i)
            Dim e = p.StandardError.ReadToEndAsync(), o = p.StandardOutput.ReadToEnd()
            p.WaitForExit()
            Assert.True(p.ExitCode = 0, e.Result)
            Return o
        End Using
    End Function

    <Theory> <InlineData("mp3", 2, 44100)> <InlineData("wav", 1, 22050)> <InlineData("flac", 6, 48000)> <InlineData("ogg", 2, 48000)>
    Public Sub Sound(ending As String, channels As Integer, rate As Integer)
        If Not Ready() Then Return
        Using t As New TempDir()
            Dim cover = t.P("τραγούδι's 1." & ending), made = t.P("made.flac"), data = RandomNumberGenerator.GetBytes(20_000)
            Run("-f", "lavfi", "-i", "sine=f=440:d=12", "-ar", rate.ToString(), "-ac", channels.ToString(), "-metadata", "title=Τίτλος", cover)
            Dim info = Media.Probe(cover)
            Assert.Equal((channels, rate, False), (info.Channels, info.Rate, info.HasPicture))
            Assert.InRange(info.Room, 20_000, 12.2 * rate * channels / 8)
            HideInSound(cover, data, made, Pw, t.P("w"), Nothing)
            Assert.Equal(data, RevealFromSound(made, Pw, t.P("w"), Nothing))
            Assert.Throws(Of NothingHiddenException)(Sub() RevealFromSound(made, "άλλος κωδικός", t.P("w"), Nothing))
            Assert.Throws(Of NothingHiddenException)(Sub() RevealFromSound(cover, Pw, t.P("w"), Nothing))
            Assert.Throws(Of InvalidDataException)(Sub() HideInSound(cover, New Byte(3_000_000) {}, t.P("x.flac"), Pw, t.P("w"), Nothing))
            Assert.False(File.Exists(t.P("w")))
            Dim raw = File.ReadAllBytes(made)
            Assert.True(raw.AsSpan().IndexOf(Text.Encoding.ASCII.GetBytes("Lavf")) < 0)
        End Using
    End Sub

    <Theory> <InlineData("mp4")> <InlineData("mkv")> <InlineData("avi")>
    Public Sub Film(ending As String)
        If Not Ready() Then Return
        Using t As New TempDir()
            Dim cover = t.P("film." & ending), made = t.P("made.mkv"), data = RandomNumberGenerator.GetBytes(60_000)
            File.WriteAllText(t.P("s.srt"), "1" & vbLf & "00:00:01,000 --> 00:00:03,000" & vbLf & "Γειά" & vbLf)
            Dim words = If(ending = "avi", Array.Empty(Of String)(), {"-map", "2", "-map", "1:a", "-c:s", If(ending = "mp4", "mov_text", "srt")})
            Run({"-f", "lavfi", "-i", "testsrc=s=320x240:r=25:d=10", "-f", "lavfi", "-i", "sine=f=300:r=48000:d=10", "-i", t.P("s.srt"), "-map", "0:v", "-map", "1:a"}.Concat(words).Concat({"-c:v", If(ending = "avi", "mpeg4", "libx264"), "-ac", "2", cover}).ToArray())
            Assert.True(Media.Probe(cover).HasPicture)
            HideInSound(cover, data, made, Pw, t.P("w"), Nothing)
            Assert.Equal(data, RevealFromSound(made, Pw, t.P("w"), Nothing))
            ' the picture is the very same, and nothing was lost
            Dim md5 = Function(f As String) Run("-v", "error", "-i", f, "-map", "0:v:0", "-f", "framemd5", "-c:v", "rawvideo", "-").Split(vbLf).Where(Function(l) Not l.StartsWith("#")).Select(Function(l) l.Split(","c).Last()).ToArray()
            Assert.Equal(md5(cover), md5(made))
            Dim list = Run("-v", "error", "-i", made, "-map", "0", "-c", "copy", "-t", "1", "-f", "framecrc", "-")
            Assert.Equal(If(ending = "avi", 2, 4), list.Split(vbLf).Where(Function(l) l.StartsWith("#codec_id")).Count())
            Assert.InRange(Media.Probe(made).Seconds, 9.8, 10.3)
        End Using
    End Sub

    <Fact> Public Sub SilentFilmIsRefused()
        If Not Ready() Then Return
        Using t As New TempDir()
            Run("-f", "lavfi", "-i", "testsrc=s=160x120:r=10:d=1", t.P("f.mp4"))
            Assert.Null(Media.Probe(t.P("f.mp4")))
            Assert.Throws(Of InvalidDataException)(Sub() HideInSound(t.P("f.mp4"), {1}, t.P("o.mkv"), Pw, t.P("w"), Nothing))
            Assert.Null(Media.Probe(t.P("missing.mp3")))
        End Using
    End Sub
End Class
