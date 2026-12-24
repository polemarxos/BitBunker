Option Strict On
Option Explicit On

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

Public Enum CoverKind
    Other
    Picture
    Sound
    Video
End Enum

''' <summary>ffmpeg is needed and not there yet.</summary>
Public Class NeedsFfmpegException
    Inherits InvalidOperationException
    Public Sub New()
        MyBase.New(Tr("This needs ffmpeg, which is not installed yet."))
    End Sub
End Class

''' <summary>What ffmpeg says about a file's first sound track.</summary>
Public Class SoundInfo
    Public Property Rate As Integer
    Public Property Channels As Integer
    Public Property Seconds As Double
    Public Property HasPicture As Boolean
    ''' <summary>About how many bytes fit: one bit for every sample.</summary>
    Public ReadOnly Property Room As Long
        Get
            Return Math.Max(0L, CLng(Seconds * Rate) * Channels \ 8 - Stego.HeadSize)
        End Get
    End Property
End Class

''' <summary>
''' Sound and video for hiding. The first sound track becomes plain 16-bit samples, carries the files in its lowest
''' bits, and is saved lossless (FLAC). A film's picture is copied as it is, never compressed again.
''' </summary>
Public Module Media

    ''' <summary>Full path of ffmpeg, or "".</summary>
    Public Property Ffmpeg As String = ""

    Private ReadOnly SoundEndings As String() = {".mp3", ".wav", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wma"}
    Private ReadOnly VideoEndings As String() = {".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v", ".wmv", ".mpg", ".mpeg", ".ts"}
    Private ReadOnly PictureEndings As String() = {".png", ".jpg", ".jpeg", ".bmp"}

    Public Function KindOf(file_ As String) As CoverKind
        Dim ending = Path.GetExtension(file_).ToLowerInvariant()
        If PictureEndings.Contains(ending) Then Return CoverKind.Picture
        If SoundEndings.Contains(ending) Then Return CoverKind.Sound
        If VideoEndings.Contains(ending) Then Return CoverKind.Video
        Return CoverKind.Other
    End Function

    ''' <summary>The ending of the new file when something is hidden inside.</summary>
    Public Function InsideEnding(kind As CoverKind) As String
        Return If(kind = CoverKind.Sound, ".flac", If(kind = CoverKind.Video, ".mkv", ".png"))
    End Function

    Private Function Run(arguments As IEnumerable(Of String), token As CancellationToken, ByRef output As Byte(), ByRef messages As String) As Integer
        If Ffmpeg = "" Then Throw New NeedsFfmpegException()
        Dim info As New ProcessStartInfo(Ffmpeg) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardError = True, .RedirectStandardOutput = True,
                                                       .RedirectStandardInput = True, .StandardErrorEncoding = Encoding.UTF8}
        For Each a In {"-hide_banner", "-nostdin", "-y"}.Concat(arguments)
            info.ArgumentList.Add(a)
        Next
        Using p = Process.Start(info), result As New MemoryStream()
            Dim said = p.StandardError.ReadToEndAsync()
            Using token.Register(Sub()
                                     Try
                                         p.Kill(True)
                                     Catch ex As Exception When TypeOf ex Is InvalidOperationException OrElse TypeOf ex Is ComponentModel.Win32Exception
                                     End Try
                                 End Sub)
                p.StandardOutput.BaseStream.CopyTo(result)
                p.WaitForExit()
            End Using
            token.ThrowIfCancellationRequested()
            output = result.ToArray()
            messages = said.Result
            Return p.ExitCode
        End Using
    End Function

    Private Sub Need(arguments As IEnumerable(Of String), token As CancellationToken)
        Dim output As Byte() = Nothing, messages = ""
        If Run(arguments, token, output, messages) <> 0 Then
            Dim last = messages.Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries).LastOrDefault()
            Throw New InvalidDataException(Tr("ffmpeg could not work with this file: {0}", last))
        End If
    End Sub

    ''' <summary>Nothing when the file has no sound ffmpeg can read.</summary>
    Public Function Probe(file_ As String, Optional token As CancellationToken = Nothing) As SoundInfo
        Dim wav As Byte() = Nothing, messages = ""
        ' a very short WAV: its header tells the real rate and number of channels
        If Run({"-i", file_, "-map", "0:a:0", "-t", "0.05", "-c:a", "pcm_s16le", "-f", "wav", "pipe:1"}, token, wav, messages) <> 0 OrElse wav.Length < 44 Then Return Nothing
        Dim at = wav.AsSpan().IndexOf(Encoding.ASCII.GetBytes("fmt "))
        If at < 0 Then Return Nothing
        Dim result As New SoundInfo With {.Channels = BitConverter.ToUInt16(wav, at + 10), .Rate = BitConverter.ToInt32(wav, at + 12)}
        Dim input = messages.Split({"Output #0"}, StringSplitOptions.None)(0)
        Dim d = Regex.Match(input, "Duration: (\d+):(\d+):(\d+(?:\.\d+)?)")
        If d.Success Then result.Seconds = Integer.Parse(d.Groups(1).Value) * 3600.0 + Integer.Parse(d.Groups(2).Value) * 60 + Double.Parse(d.Groups(3).Value, CultureInfo.InvariantCulture)
        ' the cover picture of a song does not make it a film
        result.HasPicture = Regex.Matches(input, "Stream #0:.*: Video:.*").Any(Function(m) Not m.Value.Contains("attached pic"))
        Return result
    End Function

    Private Sub Decode(source As String, target As String, isFilm As Boolean, token As CancellationToken)
        ' in a film gaps become silence, so that the sound stays in step with the picture
        Dim sync = If(isFilm, {"-af", "aresample=async=1:first_pts=0"}, Array.Empty(Of String)())
        Need({"-v", "error", "-i", source, "-map", "0:a:0"}.Concat(sync).Concat({"-c:a", "pcm_s16le", "-f", "s16le", target}), token)
    End Sub

    ''' <summary>work is a file name that may be used and is deleted again.</summary>
    Public Sub HideInSound(cover As String, payload As Byte(), output As String, password As String, work As String, token As CancellationToken)
        Dim info = Probe(cover, token)
        If info Is Nothing Then Throw New InvalidDataException(Tr("There is no sound in this file. Use the end of the file instead."))
        Try
            Decode(cover, work, info.HasPicture, token)
            Using samples As New FileSlots(work, 2, True)
                HideInSlots(samples, payload, password, token)
            End Using
            Dim raw = {"-v", "error", "-f", "s16le", "-ar", info.Rate.ToString(CultureInfo.InvariantCulture), "-ac", info.Channels.ToString(CultureInfo.InvariantCulture), "-i", work, "-i", cover}
            If info.HasPicture Then
                ' subtitles of MP4 films are plain text, but in a form that MKV does not know
                Dim words = If({".mp4", ".mov", ".m4v"}.Contains(Path.GetExtension(cover).ToLowerInvariant()), "srt", "copy")
                Need(raw.Concat({"-map", "1:v:0", "-map", "0:a:0", "-map", "1:a?", "-map", "-1:a:0", "-map", "1:s?", "-map", "1:t?", "-map_metadata", "1", "-map_chapters", "1",
                                 "-c", "copy", "-c:s", words, "-c:a:0", "flac", "-disposition:a:0", "default", "-fflags", "+bitexact", "-flags:a:0", "+bitexact", "-f", "matroska", output}), token)
            Else
                Need(raw.Concat({"-map", "0:a:0", "-map_metadata", "1", "-c:a", "flac", "-fflags", "+bitexact", "-flags:a", "+bitexact", "-f", "flac", output}), token)
            End If
        Finally
            If File.Exists(work) Then File.Delete(work)
        End Try
    End Sub

    Public Function RevealFromSound(source As String, password As String, work As String, token As CancellationToken) As Byte()
        If Probe(source, token) Is Nothing Then Throw New NothingHiddenException()
        Try
            Decode(source, work, False, token)
            Using samples As New FileSlots(work, 2, False)
                Return RevealFromSlots(samples, password, token)
            End Using
        Finally
            If File.Exists(work) Then File.Delete(work)
        End Try
    End Function
End Module
