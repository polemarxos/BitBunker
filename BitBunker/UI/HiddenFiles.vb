Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography
Imports System.Threading

Public Enum HideMethod
    Inside
    BehindFile
End Enum

''' <summary>A picture as red, green, blue bytes.</summary>
Public Class PixelData
    Public Width, Height As Integer
    Public Samples As Byte()

    ''' <summary>Only the size, without unpacking the whole picture.</summary>
    Public Shared Function SizeOf(file_ As String) As Size
        Using fs As New FileStream(file_, FileMode.Open, FileAccess.Read, FileShare.Read), img = Image.FromStream(fs, False, False)
            Return img.Size
        End Using
    End Function

    Public Shared Function Load(file_ As String) As PixelData
        Using fs As New FileStream(file_, FileMode.Open, FileAccess.Read, FileShare.Read), img = Image.FromStream(fs, False, True)
            Turn(img)
            Dim result As New PixelData With {.Width = img.Width, .Height = img.Height}
            If CLng(img.Width) * img.Height * 3 > 2_000_000_000L Then Throw New InvalidDataException(Tr("The picture is too large."))
            Dim src = DirectCast(img, Bitmap), own As Bitmap = Nothing
            If (img.Flags And ImageFlags.HasAlpha) <> 0 Then
                ' see-through parts become white: the new picture has no transparency
                own = New Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb)
                Using g = Graphics.FromImage(own)
                    g.Clear(Color.White)
                    g.DrawImage(img, New Rectangle(0, 0, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel)
                End Using
                src = own
            End If
            ReDim result.Samples(img.Width * img.Height * 3 - 1)
            Dim d = src.LockBits(New Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb)
            Try
                Dim row_(img.Width * 3 - 1) As Byte
                For y = 0 To img.Height - 1
                    Marshal.Copy(IntPtr.Add(d.Scan0, y * d.Stride), row_, 0, row_.Length)
                    Dim at = y * row_.Length
                    For x = 0 To row_.Length - 1 Step 3
                        result.Samples(at + x) = row_(x + 2)
                        result.Samples(at + x + 1) = row_(x + 1)
                        result.Samples(at + x + 2) = row_(x)
                    Next
                Next
            Finally
                src.UnlockBits(d)
                own?.Dispose()
            End Try
            Return result
        End Using
    End Function

    ''' <summary>Phone photos carry "turn me" in their notes; the new picture has no notes, so it is turned for real.</summary>
    Private Shared Sub Turn(img As Image)
        If Not img.PropertyIdList.Contains(&H112) Then Return
        Dim value = img.GetPropertyItem(&H112).Value
        If value Is Nothing OrElse value.Length < 1 Then Return
        Dim how = {RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipNone, RotateFlipType.RotateNoneFlipX, RotateFlipType.Rotate180FlipNone, RotateFlipType.Rotate180FlipX,
                   RotateFlipType.Rotate90FlipX, RotateFlipType.Rotate90FlipNone, RotateFlipType.Rotate270FlipX, RotateFlipType.Rotate270FlipNone}
        If value(0) > 1 AndAlso value(0) <= 8 Then img.RotateFlip(how(value(0)))
    End Sub
End Class

''' <summary>The whole job: encrypt, hide, read back. Nothing gets its final name before the check.</summary>
Public Module HiddenFiles

    Public Function Hide(source As String, contents As FolderScan, cover As String, output As String, method As HideMethod, password As String,
                         locking As IProgress(Of Long), checking As IProgress(Of Long), hiding As IProgress(Of Long), token As CancellationToken) As VaultReport
        If File.Exists(output) OrElse Directory.Exists(output) Then Throw New IOException(Tr("There is already a file with this name: {0}", output))
        Dim stem = output & "." & Guid.NewGuid().ToString("N").Substring(0, 8)
        Dim vault = stem & ".a.part", made = stem & ".b.part", back = stem & ".c.part", work = stem & ".d.part"
        Try
            Dim report = EncryptFolder(source, vault, password, locking, checking, token, contents)
            Dim kind = KindOf(cover)
            If method = HideMethod.Inside AndAlso kind = CoverKind.Picture Then
                Dim pixels = PixelData.Load(cover)
                If New FileInfo(vault).Length > Capacity(pixels.Width, pixels.Height) Then Throw New InvalidDataException(Tr("The files do not fit inside this file."))
                HideInSamples(pixels.Samples, File.ReadAllBytes(vault), password, token)
                Using fs As New FileStream(made, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16)
                    WritePng(fs, pixels.Width, pixels.Height, pixels.Samples)
                    fs.Flush(True)
                End Using
                pixels = Nothing
                token.ThrowIfCancellationRequested()
                File.WriteAllBytes(back, RevealFromSamples(PixelData.Load(made).Samples, password, token))
            ElseIf method = HideMethod.Inside Then
                If New FileInfo(vault).Length > 1_900_000_000L Then Throw New InvalidDataException(Tr("The files do not fit inside this file."))
                HideInSound(cover, File.ReadAllBytes(vault), made, password, work, token)
                File.WriteAllBytes(back, RevealFromSound(made, password, work, token))
            Else
                HideBehind(cover, vault, made, password, hiding, token)
                If Not TryRevealBehind(made, back, password, Nothing, token) Then Throw New InvalidDataException(Tr("The check after hiding failed, so nothing was kept."))
            End If
            If Not SameFile(vault, back) Then Throw New InvalidDataException(Tr("The check after hiding failed, so nothing was kept."))
            File.Move(made, output)
            Return report
        Finally
            For Each f In {vault, made, back, work}
                If File.Exists(f) Then File.Delete(f)
            Next
        End Try
    End Function

    Private Function SameFile(a As String, b As String) As Boolean
        Using x = File.OpenRead(a), y = File.OpenRead(b)
            Return x.Length = y.Length AndAlso SHA256.HashData(x).AsSpan().SequenceEqual(SHA256.HashData(y))
        End Using
    End Function

    Public Function Reveal(source As String, targetFolder As String, password As String, progress As IProgress(Of Long), token As CancellationToken) As VaultReport
        If Directory.Exists(targetFolder) OrElse File.Exists(targetFolder) Then Throw New IOException(Tr("There is already a folder with this name: {0}", targetFolder))
        ' a locked folder from the first test versions
        If LooksLikeVault(source) Then Return DecryptFolder(source, targetFolder, password, progress, token)
        Dim stem = targetFolder & "." & Guid.NewGuid().ToString("N").Substring(0, 8), vault = stem & ".a.part"
        Try
            If Not TryRevealBehind(source, vault, password, progress, token) Then
                Select Case KindOf(source)
                    Case CoverKind.Picture : File.WriteAllBytes(vault, RevealFromSamples(PixelData.Load(source).Samples, password, token))
                    Case CoverKind.Sound, CoverKind.Video : File.WriteAllBytes(vault, RevealFromSound(source, password, stem & ".d.part", token))
                    Case Else : Throw New NothingHiddenException()
                End Select
            End If
            Return DecryptFolder(vault, targetFolder, password, Nothing, token)
        Finally
            If File.Exists(vault) Then File.Delete(vault)
        End Try
    End Function
End Module
