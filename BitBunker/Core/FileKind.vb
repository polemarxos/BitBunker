Option Strict On

Imports System.Linq
Imports System.Text

''' <summary>What a file is, going by its contents.</summary>
Public Structure FileKind
    ''' <summary>With the dot; "" when the contents are not known.</summary>
    Public Ending As String
    ''' <summary>The plain word for it: Photo, Video...</summary>
    Public Word As String
    ''' <summary>How many bits had to be right by chance for this answer to be wrong.</summary>
    Public Bits As Integer

    Private Shared Function Make(ending As String, word As String, bits As Integer) As FileKind
        Return New FileKind With {.Ending = ending, .Word = word, .Bits = bits}
    End Function

    Private Shared Function Has(b As Byte(), at As Integer, text_ As String) As Boolean
        If b.Length < at + text_.Length Then Return False
        For i = 0 To text_.Length - 1
            If b(at + i) <> AscW(text_(i)) Then Return False
        Next
        Return True
    End Function

    ''' <summary>head = the first bytes (up to 4 KB), tail = the last ones, asked for only when they are needed.</summary>
    Public Shared Function Look(head As Byte(), tail As Func(Of Byte())) As FileKind
        Dim photo = Tr("Photo"), video = Tr("Video"), sound = Tr("Sound"), doc = Tr("Document"), other = Tr("File"), pack = Tr("Archive")
        If head.Length < 4 Then Return Make("", other, 0)
        If Has(head, 4, "ftyp") Then
            Dim brand = If(head.Length >= 12, Encoding.Latin1.GetString(head, 8, 4), "")
            Select Case brand.Trim().ToLowerInvariant()
                Case "heic", "heix", "mif1", "msf1", "hevc" : Return Make(".heic", photo, 32)
                Case "avif", "avis" : Return Make(".avif", photo, 32)
                Case "qt" : Return Make(".mov", video, 32)
                Case "m4a", "m4b" : Return Make(".m4a", sound, 32)
                Case "crx" : Return Make(".cr3", photo, 32)
            End Select
            Return Make(If(brand.StartsWith("3g", StringComparison.OrdinalIgnoreCase), ".3gp", ".mp4"), video, 32)
        End If
        If Has(head, 4, "moov") OrElse Has(head, 4, "mdat") Then Return Make(".mov", video, 32)
        If Has(head, 0, ChrW(&HFF) & ChrW(&HD8) & ChrW(&HFF)) Then Return Make(".jpg", photo, 24)
        If Has(head, 0, ChrW(&H89) & "PNG") Then Return Make(".png", photo, 32)
        If Has(head, 0, "GIF8") Then Return Make(".gif", photo, 32)
        If Has(head, 0, "RIFF") Then
            If Has(head, 8, "WEBP") Then Return Make(".webp", photo, 64)
            If Has(head, 8, "WAVE") Then Return Make(".wav", sound, 64)
            If Has(head, 8, "AVI ") Then Return Make(".avi", video, 64)
        End If
        If Has(head, 0, ChrW(&H1A) & "E" & ChrW(&HDF) & ChrW(&HA3)) Then
            Return If(Encoding.Latin1.GetString(head, 0, Math.Min(64, head.Length)).Contains("webm"), Make(".webm", video, 32), Make(".mkv", video, 32))
        End If
        If Has(head, 0, "ID3") Then Return Make(".mp3", sound, 24)
        If Has(head, 0, "fLaC") Then Return Make(".flac", sound, 32)
        If Has(head, 0, "OggS") Then Return Make(If(Has(head, 28, "OpusHead"), ".opus", ".ogg"), sound, 32)
        If Has(head, 0, "#!AMR") Then Return Make(".amr", sound, 40)
        If Has(head, 0, "%PDF") Then Return Make(".pdf", doc, 32)
        If Has(head, 0, "{\rtf") Then Return Make(".rtf", doc, 40)
        If Has(head, 0, "PK" & ChrW(3) & ChrW(4)) Then
            ' the names of the files inside are at the end
            Dim names = Encoding.Latin1.GetString(head) & Encoding.Latin1.GetString(tail())
            If names.Contains("mimetypeapplication/epub+zip") Then Return Make(".epub", doc, 32)
            If names.Contains("mimetypeapplication/vnd.oasis.opendocument.text") Then Return Make(".odt", doc, 32)
            If names.Contains("mimetypeapplication/vnd.oasis.opendocument.spreadsheet") Then Return Make(".ods", doc, 32)
            If names.Contains("word/document") Then Return Make(".docx", doc, 32)
            If names.Contains("xl/workbook") Then Return Make(".xlsx", doc, 32)
            If names.Contains("ppt/presentation") Then Return Make(".pptx", doc, 32)
            If names.Contains("AndroidManifest.xml") Then Return Make(".apk", other, 32)
            Return Make(".zip", pack, 32)
        End If
        If Has(head, 0, "Rar!") Then Return Make(".rar", pack, 32)
        If Has(head, 0, "7z" & ChrW(&HBC) & ChrW(&HAF)) Then Return Make(".7z", pack, 32)
        If Has(head, 0, ChrW(&H1F) & ChrW(&H8B) & ChrW(8)) Then Return Make(".gz", pack, 24)
        If Has(head, 0, ChrW(&HD0) & ChrW(&HCF) & ChrW(&H11) & ChrW(&HE0)) Then Return Make(".doc", doc, 32)
        If Has(head, 0, "SQLite format 3") Then Return Make(".db", other, 100)
        If Has(head, 0, "8BPS") Then Return Make(".psd", photo, 32)
        If Has(head, 0, "II*" & ChrW(0)) OrElse Has(head, 0, "MM" & ChrW(0) & "*") Then Return Make(".tif", photo, 32)
        If head.Length >= 189 AndAlso head(0) = &H47 AndAlso head(188) = &H47 Then Return Make(".ts", video, If(head.Length >= 565 AndAlso head(376) = &H47 AndAlso head(564) = &H47, 32, 16))
        If Has(head, 0, "BM") AndAlso head.Length > 10 AndAlso head(6) = 0 AndAlso head(7) = 0 AndAlso head(8) = 0 AndAlso head(9) = 0 Then Return Make(".bmp", photo, 48)
        If Has(head, 0, "MZ") AndAlso Encoding.Latin1.GetString(head, 0, Math.Min(256, head.Length)).Contains("This program") Then Return Make(".exe", other, 64)
        Dim bits = TextBits(head)
        If bits > 0 Then
            Dim start = Encoding.Latin1.GetString(head, 0, Math.Min(200, head.Length)).TrimStart().ToLowerInvariant()
            Return Make(If(start.StartsWith("<!doctype html") OrElse start.StartsWith("<html"), ".html", If(start.StartsWith("<?xml"), ".xml", ".txt")), Tr("Text"), bits)
        End If
        ' last, because it is the weakest mark: an MP3 without a title
        If head(0) = &HFF AndAlso (head(1) = &HFB OrElse head(1) = &HF3 OrElse head(1) = &HFA) Then Return Make(".mp3", sound, 14)
        Return Make("", other, 0)
    End Function

    ''' <summary>0 = not text. Random bytes are almost never valid text for long.</summary>
    Private Shared Function TextBits(head As Byte()) As Integer
        Dim text_ As String = Nothing, strict As New UTF8Encoding(False, True)
        ' in a longer file the last letter may be cut in the middle
        For cut = 0 To If(head.Length = 4096, 3, 0)
            Try
                text_ = strict.GetString(head, 0, head.Length - cut)
                Exit For
            Catch ex As DecoderFallbackException
            End Try
        Next
        If text_ Is Nothing Then Return 0
        If text_.Any(Function(c) c < " "c AndAlso c <> vbLf AndAlso c <> vbCr AndAlso c <> vbTab) Then Return 0
        Return CInt(Math.Min(200, text_.Length * 1.3))
    End Function
End Structure
