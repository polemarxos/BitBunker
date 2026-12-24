Option Strict On

Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>ffmpeg for sound and video, kept in the "tools" folder next to BitBunker.exe.</summary>
Public Module FfmpegSupport

    Private Const Builds As String = "https://github.com/BtbN/FFmpeg-Builds/releases/"

    Public Function IsReady() As Boolean
        Dim f = Path.Combine(DriveSupport.ToolsFolder(), "ffmpeg.exe")
        Media.Ffmpeg = If(File.Exists(f), f, "")
        Return Media.Ffmpeg <> ""
    End Function

    ''' <summary>Gets the newest stable build once, and compares it with the SHA-256 list of the same release.</summary>
    Public Async Function InstallAsync(progress As IProgress(Of (Done As Long, Total As Long)), token As CancellationToken) As Task
        Directory.CreateDirectory(DriveSupport.ToolsFolder())
        Dim zip = Path.Combine(DriveSupport.ToolsFolder(), "ffmpeg.zip.part"), exe = Path.Combine(DriveSupport.ToolsFolder(), "ffmpeg.exe")
        Try
            Using http As New HttpClient()
                Dim list = Await http.GetStringAsync(Builds & "download/latest/checksums.sha256", token)
                Dim best = Regex.Matches(list, "^([0-9a-fA-F]{64})\s+\*?(ffmpeg-n(\d+)\.(\d+)\S*-win64-gpl-\d+\.\d+\.zip)\s*$", RegexOptions.Multiline).
                    OrderByDescending(Function(m) Integer.Parse(m.Groups(3).Value) * 1000 + Integer.Parse(m.Groups(4).Value)).FirstOrDefault()
                If best Is Nothing Then Throw New InvalidDataException(Tr("ffmpeg was not found on its download page."))
                Using response = Await http.GetAsync(Builds & "download/latest/" & best.Groups(2).Value, HttpCompletionOption.ResponseHeadersRead, token)
                    response.EnsureSuccessStatusCode()
                    Dim total = If(response.Content.Headers.ContentLength, 0L), done = 0L
                    Using source = Await response.Content.ReadAsStreamAsync(token), output As New FileStream(zip, FileMode.Create, FileAccess.Write)
                        Dim buffer((1 << 18) - 1) As Byte
                        Dim n = Await source.ReadAsync(buffer, token)
                        While n > 0
                            Await output.WriteAsync(buffer.AsMemory(0, n), token)
                            done += n
                            progress?.Report((done, total))
                            n = Await source.ReadAsync(buffer, token)
                        End While
                    End Using
                End Using
                Using check As New FileStream(zip, FileMode.Open, FileAccess.Read)
                    If Not Convert.ToHexString(Await SHA256.HashDataAsync(check, token)).Equals(best.Groups(1).Value, StringComparison.OrdinalIgnoreCase) Then
                        Throw New InvalidDataException(Tr("The downloaded ffmpeg is damaged, so it was not kept."))
                    End If
                End Using
            End Using
            Await Task.Run(Sub()
                               Using archive = ZipFile.OpenRead(zip)
                                   archive.Entries.First(Function(e) e.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase)).ExtractToFile(exe & ".part", overwrite:=True)
                                   Dim terms = archive.Entries.FirstOrDefault(Function(e) e.Name = "LICENSE.txt")
                                   terms?.ExtractToFile(Path.Combine(DriveSupport.ToolsFolder(), "ffmpeg-LICENSE.txt"), overwrite:=True)
                               End Using
                               File.Move(exe & ".part", exe, overwrite:=True)
                           End Sub, token)
            Log.Write("ffmpeg installed in the tools folder")
        Finally
            For Each f In {zip, exe & ".part"}
                If File.Exists(f) Then File.Delete(f)
            Next
        End Try
        IsReady()
    End Function
End Module
