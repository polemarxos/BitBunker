Imports System.IO

''' <summary>
''' Tiny file logger: %AppData%\BitBunker\app.log (rotated at 1 MB). Only errors and actions that change something are
''' written, so the app does not write to the disk all the time.
''' </summary>
Public Module Log
    Private ReadOnly _lock As New Object()

    Public Sub Write(message As String, Optional ex As Exception = Nothing, Optional full As Boolean = False)
        Try
            SyncLock _lock
                Dim dir As String = AppSettings.DataFolder
                Directory.CreateDirectory(dir)
                Dim f As String = Path.Combine(dir, "app.log")
                If File.Exists(f) AndAlso New FileInfo(f).Length > 1024L * 1024 Then
                    File.Copy(f, f & ".old", True)
                    File.Delete(f)
                End If
                Dim line As String = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "  " & message
                If ex IsNot Nothing Then
                    line &= "  [" & ex.GetType().Name & ": " & ex.Message & "]"
                    ' unexpected errors keep the full stack trace, so the place of a crash can be found
                    If TypeOf ex Is NullReferenceException OrElse TypeOf ex Is InvalidOperationException OrElse
                       TypeOf ex Is ArgumentException OrElse TypeOf ex Is IndexOutOfRangeException OrElse full Then
                        line &= Environment.NewLine & ex.ToString()
                    End If
                End If
                File.AppendAllText(f, line & Environment.NewLine)
            End SyncLock
        Catch
            ' logging must never throw
        End Try
    End Sub

    Public Function FilePath() As String
        Return Path.Combine(AppSettings.DataFolder, "app.log")
    End Function

    ''' <summary>
    ''' The log for a bug report: a header (BitBunker and Windows versions) and the last part of the log (at most
    ''' maxChars, the newest lines), so it can be pasted into a message.
    ''' </summary>
    Public Function ForReport(Optional maxChars As Integer = 60000) As String
        Dim text As String = ""
        SyncLock _lock
            Try
                Dim f As String = FilePath()
                If File.Exists(f) Then
                    Using fs As New FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), sr As New StreamReader(fs)
                        text = sr.ReadToEnd()
                    End Using
                End If
            Catch ex As Exception
                text = "(could not read the log: " & ex.Message & ")"
            End Try
        End SyncLock
        If text.Length > maxChars Then
            text = text.Substring(text.Length - maxChars)
            Dim nl As Integer = text.IndexOf(ControlChars.Lf)
            If nl >= 0 Then text = "..." & Environment.NewLine & text.Substring(nl + 1)
        End If
        Dim header As String = "BitBunker " & GetType(Log).Assembly.GetName().Version.ToString(3) & " | " & Environment.OSVersion.VersionString &
                               " | " & If(Environment.Is64BitOperatingSystem, "64-bit", "32-bit") & " | " & Globalization.CultureInfo.CurrentUICulture.Name &
                               " | " & DateTime.Now.ToString("yyyy-MM-dd HH:mm")
        Return header & Environment.NewLine & If(text.Trim() = "", "(the log is empty)", text.TrimEnd())
    End Function
End Module
