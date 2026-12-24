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

    Public Function PickVaultFile(owner As IWin32Window) As String
        Using d As New OpenFileDialog With {.Title = Tr("Choose a .vault file"), .Filter = Tr("Locked folders (*.vault)") & "|*.vault|" & Tr("All files") & "|*.*"}
            Return If(d.ShowDialog(owner) = DialogResult.OK, d.FileName, "")
        End Using
    End Function

    Public Function PickFile(owner As IWin32Window, title As String, covers As Boolean) As String
        Using d As New OpenFileDialog With {.Title = title, .Filter = If(covers, Tr("Photos and videos") & "|*.jpg;*.jpeg;*.png;*.bmp;*.mp4;*.mkv;*.mov;*.avi;*.mp3|", "") & Tr("All files") & "|*.*"}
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

    Public Function PickSave(owner As IWin32Window, current As String) As String
        Using d As New SaveFileDialog With {.Title = Tr("Save the locked folder as"), .Filter = Tr("Locked folders (*.vault)") & "|*.vault", .DefaultExt = "vault", .OverwritePrompt = False}
            Try
                d.InitialDirectory = Path.GetDirectoryName(current)
                d.FileName = Path.GetFileName(current)
            Catch ex As ArgumentException
            End Try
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

    ''' <summary>Folders that must never be deleted after locking: drives, Windows, programs, the user's own folder, this app.</summary>
    Public Function IsProtected(folder As String) As Boolean
        Dim full = Path.GetFullPath(folder)
        If Path.GetPathRoot(full).TrimEnd("\"c).Equals(full.TrimEnd("\"c), StringComparison.OrdinalIgnoreCase) Then Return True
        For Each special In {Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData}
            Dim p = Environment.GetFolderPath(special)
            If p <> "" AndAlso (IsInside(p, full) OrElse IsInside(full, p)) Then Return True
        Next
        For Each p In {Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                       Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppContext.BaseDirectory}
            If p <> "" AndAlso IsInside(p, full) Then Return True
        Next
        Return False
    End Function
End Module
