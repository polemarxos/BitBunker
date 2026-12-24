Imports System.Diagnostics
Imports System.IO
Imports System.Windows.Forms

''' <summary>Small things Windows does for us.</summary>
Public Module Shell

    Public Function PickFolder(owner As IWin32Window, title As String, Optional start As String = "") As String
        Using d As New FolderBrowserDialog With {.Description = title, .UseDescriptionForTitle = True, .ShowNewFolderButton = True}
            If start <> "" AndAlso Directory.Exists(start) Then d.InitialDirectory = start
            Return If(d.ShowDialog(owner) = DialogResult.OK, d.SelectedPath, "")
        End Using
    End Function

    Public Function PickFile(owner As IWin32Window, title As String, covers As Boolean) As String
        Using d As New OpenFileDialog With {.Title = title, .Filter = If(covers, Tr("Photos, sound and video") & "|*.jpg;*.jpeg;*.png;*.bmp;*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v;*.wmv;*.mpg;*.mpeg;*.ts|", "") & Tr("All files") & "|*.*"}
            Return If(d.ShowDialog(owner) = DialogResult.OK, d.FileName, "")
        End Using
    End Function

    Public Function PickSaveAny(owner As IWin32Window, current As String) As String
        Dim ending = Path.GetExtension(current)
        Using d As New SaveFileDialog With {.Title = Tr("Save as"), .Filter = If(ending = "", "", "*" & ending & "|*" & ending & "|") & Tr("All files") & "|*.*", .OverwritePrompt = False}
            If current <> "" Then
                d.InitialDirectory = Path.GetDirectoryName(current)
                d.FileName = Path.GetFileName(current)
            End If
            Return If(d.ShowDialog(owner) = DialogResult.OK, d.FileName, "")
        End Using
    End Function

    ''' <summary>Opens Explorer with the file or folder selected.</summary>
    Public Sub Reveal(path_ As String)
        Run("explorer.exe", "/select,""" & path_ & """")
    End Sub

    ''' <summary>
    ''' Shows a folder or a drive in Explorer. Windows gets the path itself, not a command line for explorer.exe:
    ''' that one misreads a quoted "X:\" and then shows its start folder instead.
    ''' </summary>
    Public Sub OpenFolder(path_ As String)
        OpenLink(path_)
    End Sub

    Public Sub OpenLink(url As String)
        Try
            Process.Start(New ProcessStartInfo(url) With {.UseShellExecute = True})
        Catch ex As Exception
            Log.Write("Could not open " & url, ex)
        End Try
    End Sub

    Private Sub Run(exe As String, arguments As String)
        Try
            Process.Start(New ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), exe), arguments) With {.UseShellExecute = False})
        Catch ex As Exception
            Log.Write("Could not start " & exe, ex)
        End Try
    End Sub

    ''' <summary>"name.ext", or "name (2).ext" when that exists.</summary>
    Public Function FreePath(wanted As String) As String
        If Not File.Exists(wanted) AndAlso Not Directory.Exists(wanted) Then Return wanted
        Dim stem = Path.Combine(Path.GetDirectoryName(wanted), Path.GetFileNameWithoutExtension(wanted)), ext = Path.GetExtension(wanted), i = 2
        While File.Exists(stem & " (" & i & ")" & ext) OrElse Directory.Exists(stem & " (" & i & ")" & ext)
            i += 1
        End While
        Return stem & " (" & i & ")" & ext
    End Function
End Module
