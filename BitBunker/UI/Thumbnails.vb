Option Strict On

Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Security.Cryptography
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>Small pictures of photos and videos in a vault, made in memory: nothing unencrypted is written to the disk.</summary>
Public Module Thumbnails
    Private Const BiggestPhoto As Long = 60L << 20
    ''' <summary>A video given to ffmpeg through a pipe: enough for the first picture of most phone videos.</summary>
    Private Const VideoStart As Long = 48L << 20

    Private ReadOnly Videos As New HashSet(Of String)({".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".3gp", ".mpg", ".mpeg", ".ts"}, StringComparer.OrdinalIgnoreCase)

    ''' <summary>Nothing when it is not a picture, cannot be read, or the video needs ffmpeg.</summary>
    Public Function Make(store As FileStore, n As VaultNode, size As Integer, driveLetter As String, token As CancellationToken) As Bitmap
        If Videos.Contains(Path.GetExtension(n.Name)) Then Return FromVideo(store, n, size, driveLetter, token)
        If n.Size <= 0 OrElse n.Size > BiggestPhoto Then Return Nothing
        Dim data(CInt(n.Size) - 1) As Byte
        Try
            ReadInto(store, n, data, token)
            Return FromImageBytes(data, size)
        Finally
            CryptographicOperations.ZeroMemory(data)
        End Try
    End Function

    Private Sub ReadInto(store As FileStore, n As VaultNode, data As Byte(), token As CancellationToken)
        store.OpenNode(n)
        Try
            Dim pos = 0
            While pos < data.Length
                token.ThrowIfCancellationRequested()
                Dim got = store.Read(n, pos, data, pos, Math.Min(1 << 20, data.Length - pos))
                If got = 0 Then Throw New EndOfStreamException()
                pos += got
            End While
        Finally
            store.CloseNode(n)
        End Try
    End Sub

    Private Function FromImageBytes(data As Byte(), size As Integer) As Bitmap
        Using ms As New MemoryStream(data, False), img = Image.FromStream(ms, False, False)
            ' phones mark the photo as turned instead of turning the pixels
            Try
                If Array.IndexOf(img.PropertyIdList, &H112) >= 0 Then
                    Select Case BitConverter.ToUInt16(img.GetPropertyItem(&H112).Value, 0)
                        Case 3 : img.RotateFlip(RotateFlipType.Rotate180FlipNone)
                        Case 6 : img.RotateFlip(RotateFlipType.Rotate90FlipNone)
                        Case 8 : img.RotateFlip(RotateFlipType.Rotate270FlipNone)
                    End Select
                End If
            Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is Runtime.InteropServices.ExternalException
            End Try
            Return Fit(img, size)
        End Using
    End Function

    Private Function Fit(img As Image, size As Integer) As Bitmap
        Dim scale = Math.Min(size / CDbl(img.Width), size / CDbl(img.Height))
        Dim w = Math.Max(1, CInt(img.Width * scale)), h = Math.Max(1, CInt(img.Height * scale))
        Dim b As New Bitmap(w, h, Imaging.PixelFormat.Format32bppArgb)
        Using g = Graphics.FromImage(b)
            g.InterpolationMode = InterpolationMode.HighQualityBicubic
            g.PixelOffsetMode = PixelOffsetMode.HighQuality
            g.DrawImage(img, 0, 0, w, h)
        End Using
        Return b
    End Function

    Private Function FromVideo(store As FileStore, n As VaultNode, size As Integer, driveLetter As String, token As CancellationToken) As Bitmap
        If Not FfmpegSupport.IsReady() OrElse n.Size <= 0 Then Return Nothing
        Dim info As New ProcessStartInfo(Media.Ffmpeg) With {.CreateNoWindow = True, .UseShellExecute = False, .RedirectStandardOutput = True, .RedirectStandardError = True}
        Dim viaDrive = driveLetter <> ""
        For Each a In {"-v", "error", "-nostdin"}
            info.ArgumentList.Add(a)
        Next
        If viaDrive Then
            For Each a In {"-ss", "1", "-i", driveLetter & ":" & n.FullPath}
                info.ArgumentList.Add(a)
            Next
            info.ArgumentList.Remove("-nostdin")
        Else
            info.RedirectStandardInput = True
            info.ArgumentList.Remove("-nostdin")
            For Each a In {"-i", "pipe:0"}
                info.ArgumentList.Add(a)
            Next
        End If
        For Each a In {"-frames:v", "1", "-vf", $"scale={size * 2}:-2", "-f", "image2pipe", "-c:v", "png", "pipe:1"}
            info.ArgumentList.Add(a)
        Next
        Using p = Process.Start(info)
            Dim errors = p.StandardError.ReadToEndAsync()
            Dim feed As Task = Task.CompletedTask
            If Not viaDrive Then
                feed = Task.Run(Sub()
                                    Dim buffer((1 << 20) - 1) As Byte, pos = 0L
                                    Try
                                        store.OpenNode(n)
                                        Try
                                            While pos < Math.Min(n.Size, VideoStart) AndAlso Not token.IsCancellationRequested
                                                Dim got = store.Read(n, pos, buffer, 0, buffer.Length)
                                                If got = 0 Then Exit While
                                                p.StandardInput.BaseStream.Write(buffer, 0, got)
                                                pos += got
                                            End While
                                        Finally
                                            store.CloseNode(n)
                                        End Try
                                    Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is ObjectDisposedException OrElse TypeOf ex Is CryptographicException
                                        ' ffmpeg has its picture and stopped reading, or the vault was locked
                                    Finally
                                        CryptographicOperations.ZeroMemory(buffer)
                                        Try
                                            p.StandardInput.Close()
                                        Catch ex As IOException
                                        End Try
                                    End Try
                                End Sub)
            End If
            Using output As New MemoryStream()
                Dim copy = p.StandardOutput.BaseStream.CopyToAsync(output)
                If Not copy.Wait(TimeSpan.FromSeconds(25)) OrElse token.IsCancellationRequested Then
                    Try
                        p.Kill()
                    Catch ex As InvalidOperationException
                    End Try
                    Return Nothing
                End If
                p.WaitForExit(5000)
                feed.Wait(5000)
                If output.Length = 0 Then Return Nothing
                Dim png = output.ToArray()
                Return FromImageBytes(png, size)
            End Using
        End Using
    End Function
End Module
