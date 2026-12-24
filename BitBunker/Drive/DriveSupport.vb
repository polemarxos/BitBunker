Option Strict On

Imports System.Diagnostics
Imports System.IO
Imports System.Net.Http
Imports System.Runtime.CompilerServices
Imports System.Security.Cryptography
Imports System.Threading
Imports System.Threading.Tasks
Imports Microsoft.Win32

''' <summary>
''' The free WinFsp driver, needed only to show a vault as a drive letter. Its installer is kept in the "tools" folder
''' next to BitBunker.exe. Windows itself keeps the installed driver in Program Files, where only administrators can
''' change it: a driver in a folder every program can write to would be a security hole.
''' </summary>
Public Module DriveSupport

    Public Const DriverVersion As String = "2.1.25156"
    Private Const InstallerName As String = "winfsp-2.1.25156.msi"
    Private Const InstallerUrl As String = "https://github.com/winfsp/winfsp/releases/download/v2.1/" & InstallerName
    Private Const InstallerSha256 As String = "073A70E00F77423E34BED98B86E600DEF93393BA5822204FAC57A29324DB9F7A"

    Public Function ToolsFolder() As String
        Return Path.Combine(AppContext.BaseDirectory, "tools")
    End Function

    ''' <summary>True when WinFsp is installed and its library can be used.</summary>
    Public Function IsReady() As Boolean
        Try
            Using k = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32).OpenSubKey("SOFTWARE\WinFsp")
                Dim dir_ = TryCast(k?.GetValue("InstallDir"), String)
                Return dir_ <> "" AndAlso Directory.Exists(Path.Combine(dir_, "bin")) AndAlso
                       Directory.GetFiles(Path.Combine(dir_, "bin"), "winfsp-*.dll").Length > 0
            End Using
        Catch ex As Exception
            Log.Write("Could not check for WinFsp", ex)
            Return False
        End Try
    End Function

    ''' <summary>Downloads the installer into tools (once), checks its SHA-256 and runs it. Windows asks for permission.</summary>
    Public Async Function InstallAsync(progress As IProgress(Of Integer), token As CancellationToken) As Task
        Directory.CreateDirectory(ToolsFolder())
        Dim msi = Path.Combine(ToolsFolder(), InstallerName)
        If Not File.Exists(msi) OrElse Not HashMatches(msi) Then Await DownloadAsync(msi, progress, token)
        ' kept open while it runs, so nothing can swap the file after the check
        Using guard As New FileStream(msi, FileMode.Open, FileAccess.Read, FileShare.Read)
            If Convert.ToHexString(Await SHA256.HashDataAsync(guard, token)) <> InstallerSha256 Then Throw New InvalidDataException(Tr("The downloaded driver file is not the right one, so it was not installed."))
            Dim info As New ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/i """ & msi & """ /qb /norestart") With {.UseShellExecute = True, .Verb = "runas"}
            Using p = Process.Start(info)
                Await p.WaitForExitAsync(token)
                Log.Write("WinFsp installer finished with code " & p.ExitCode)
                Select Case p.ExitCode
                    Case 0, 3010, 1641, 1638
                    Case 1602 : Throw New OperationCanceledException()
                    Case Else : Throw New InvalidOperationException(Tr("The driver installer stopped with code {0}.", p.ExitCode))
                End Select
            End Using
        End Using
    End Function

    Private Function HashMatches(file_ As String) As Boolean
        Using fs As New FileStream(file_, FileMode.Open, FileAccess.Read, FileShare.Read)
            Return Convert.ToHexString(SHA256.HashData(fs)) = InstallerSha256
        End Using
    End Function

    Private Async Function DownloadAsync(target As String, progress As IProgress(Of Integer), token As CancellationToken) As Task
        Dim temp = target & ".part"
        Try
            Using http As New HttpClient(), response = Await http.GetAsync(InstallerUrl, HttpCompletionOption.ResponseHeadersRead, token)
                response.EnsureSuccessStatusCode()
                Dim total = If(response.Content.Headers.ContentLength, 0L), done = 0L
                Using source = Await response.Content.ReadAsStreamAsync(token), output As New FileStream(temp, FileMode.Create, FileAccess.Write)
                    Dim buffer(81919) As Byte
                    Dim n = Await source.ReadAsync(buffer, token)
                    While n > 0
                        Await output.WriteAsync(buffer.AsMemory(0, n), token)
                        done += n
                        If total > 0 Then progress?.Report(CInt(done * 100 \ total))
                        n = Await source.ReadAsync(buffer, token)
                    End While
                End Using
            End Using
            If Not HashMatches(temp) Then Throw New InvalidDataException(Tr("The downloaded driver file is not the right one, so it was not installed."))
            File.Move(temp, target, overwrite:=True)
        Finally
            If File.Exists(temp) Then File.Delete(temp)
        End Try
    End Function
End Module
