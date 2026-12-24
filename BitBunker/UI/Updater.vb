Option Strict On

Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Reflection
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Threading.Tasks

Public Class UpdateInfo
    Public Property Version As Version
    Public Property Notes As String = ""
    Public Property PageUrl As String = ""
    Public Property ZipUrl As String = ""
    Public Property SumsUrl As String = ""
End Class

''' <summary>
''' Self-update from GitHub Releases: downloads BitBunker-win-x64.zip by its exact name (never the Setup), checks it against
''' SHA256SUMS.txt of the same release, and swaps BitBunker.exe and winfsp-msil.dll after BitBunker closes.
''' </summary>
Public Module Updater
    Public Const Repo As String = "polemarxos/BitBunker"
    Public Const ZipName As String = "BitBunker-win-x64.zip"
    Public ReadOnly ReleasesPage As String = "https://github.com/" & Repo & "/releases"
    ''' <summary>Found when BitBunker started, or by the button in Settings.</summary>
    Public Property Available As UpdateInfo
    Public Event Found()

    Public Function CurrentVersion() As Version
        Dim v = Assembly.GetExecutingAssembly().GetName().Version
        Return If(v Is Nothing, New Version(0, 0, 0), New Version(v.Major, v.Minor, Math.Max(0, v.Build)))
    End Function

    Private Function Client() As HttpClient
        Dim c As New HttpClient() With {.Timeout = TimeSpan.FromMinutes(10)}
        c.DefaultRequestHeaders.UserAgent.ParseAdd("BitBunker/" & CurrentVersion().ToString())
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json")
        Return c
    End Function

    Private Function IsGithub(url As String) As Boolean
        Dim u As Uri = Nothing
        If Not Uri.TryCreate(url, UriKind.Absolute, u) OrElse u.Scheme <> Uri.UriSchemeHttps Then Return False
        Dim h = u.Host.ToLowerInvariant()
        Return h = "github.com" OrElse h.EndsWith(".githubusercontent.com") OrElse h = "api.github.com"
    End Function

    ''' <summary>The newest release.</summary>
    Public Async Function GetLatestAsync() As Task(Of UpdateInfo)
        Using c = Client()
            Dim json = Await c.GetStringAsync("https://api.github.com/repos/" & Repo & "/releases/latest")
            Using doc = JsonDocument.Parse(json)
                Dim r = doc.RootElement, body As JsonElement
                Dim info As New UpdateInfo With {
                    .Version = UpdateLogic.ParseVersion(r.GetProperty("tag_name").GetString()),
                    .Notes = If(r.TryGetProperty("body", body) AndAlso body.ValueKind = JsonValueKind.String, body.GetString(), ""),
                    .PageUrl = r.GetProperty("html_url").GetString()}
                For Each a In r.GetProperty("assets").EnumerateArray()
                    Dim name = a.GetProperty("name").GetString(), url = a.GetProperty("browser_download_url").GetString()
                    If name.Equals(ZipName, StringComparison.OrdinalIgnoreCase) Then info.ZipUrl = url
                    If name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) Then info.SumsUrl = url
                Next
                ' only the part above "---" is for the app; the rest is the download hint for the web page
                Dim cut = info.Notes.IndexOf(vbLf & "---")
                If cut > 0 Then info.Notes = info.Notes.Substring(0, cut)
                info.Notes = info.Notes.Trim()
                Return info
            End Using
        End Using
    End Function

    ''' <summary>At start, quietly: remembers a newer version and tells the window.</summary>
    Public Async Sub CheckQuietly()
        Try
            Dim info = Await GetLatestAsync()
            If UpdateLogic.IsNewer(info.Version, CurrentVersion()) Then
                Available = info
                Log.Write("Version " & info.Version.ToString() & " is available")
                RaiseEvent Found()
            End If
        Catch ex As Exception
            ' no internet, or GitHub is busy: try again next time
        End Try
    End Sub

    ''' <summary>Downloads and checks the update; returns the folder with the new files, ready for ApplyAndRestart.</summary>
    Public Async Function DownloadAsync(info As UpdateInfo, progress As IProgress(Of Integer)) As Task(Of String)
        If Not IsGithub(info.ZipUrl) OrElse Not IsGithub(info.SumsUrl) Then Throw New InvalidDataException(Tr("This version has no file for updating. Download it from the web page instead."))
        Dim folder = Path.Combine(DriveSupport.ToolsFolder(), "update")
        If Directory.Exists(folder) Then Directory.Delete(folder, True)
        Directory.CreateDirectory(folder)
        Dim zip = Path.Combine(folder, ZipName)
        Using c = Client()
            Dim expected = UpdateLogic.HashFromSums(Await c.GetStringAsync(info.SumsUrl), ZipName)
            If expected = "" Then Throw New InvalidDataException(Tr("The download could not be checked, so it was not used."))
            Using resp = Await c.GetAsync(info.ZipUrl, HttpCompletionOption.ResponseHeadersRead)
                resp.EnsureSuccessStatusCode()
                Dim total = If(resp.Content.Headers.ContentLength, -1L)
                Using src = Await resp.Content.ReadAsStreamAsync(), dst As New FileStream(zip, FileMode.Create, FileAccess.Write)
                    Dim buf(81919) As Byte, done = 0L
                    Dim last = -1
                    Do
                        Dim n = Await src.ReadAsync(buf, 0, buf.Length)
                        If n <= 0 Then Exit Do
                        Await dst.WriteAsync(buf, 0, n)
                        done += n
                        Dim percent = If(total > 0, CInt(done * 99 \ total), 0)
                        If percent <> last Then progress?.Report(percent)
                        last = percent
                    Loop
                End Using
            End Using
            progress?.Report(100)
            Dim actual As String
            Using fs = File.OpenRead(zip)
                actual = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant()
            End Using
            If actual <> expected Then
                File.Delete(zip)
                Throw New InvalidDataException(Tr("The download could not be checked, so it was not used."))
            End If
        End Using
        Dim found As New List(Of String)
        Using z = ZipFile.OpenRead(zip)
            For Each e In z.Entries
                If e.Name.Equals("BitBunker.exe", StringComparison.OrdinalIgnoreCase) OrElse e.Name.Equals("winfsp-msil.dll", StringComparison.OrdinalIgnoreCase) Then
                    e.ExtractToFile(Path.Combine(folder, e.Name & ".new"), True)
                    found.Add(e.Name)
                End If
            Next
        End Using
        File.Delete(zip)
        If Not found.Contains("BitBunker.exe", StringComparer.OrdinalIgnoreCase) Then Throw New InvalidDataException(Tr("The download could not be checked, so it was not used."))
        Return folder
    End Function

    ''' <summary>After BitBunker exits: replaces its files (retrying while they are still in use) and starts the new one.</summary>
    Public Sub ApplyAndRestart(folder As String)
        Dim sys = Environment.SystemDirectory, app = AppContext.BaseDirectory
        Dim lines = {
            "@echo off",
            "set /a n=0",
            ":retry",
            """%BB_PING%"" -n 3 127.0.0.1 >nul",
            "move /y ""%BB_NEW%\BitBunker.exe.new"" ""%BB_APP%\BitBunker.exe"" >nul 2>&1 || goto again",
            "if exist ""%BB_NEW%\winfsp-msil.dll.new"" move /y ""%BB_NEW%\winfsp-msil.dll.new"" ""%BB_APP%\winfsp-msil.dll"" >nul 2>&1",
            "goto ok",
            ":again",
            "set /a n+=1",
            "if %n% lss 30 goto retry",
            ":ok",
            "start """" ""%BB_APP%\BitBunker.exe"" --updated"}
        Dim script = Path.Combine(folder, "swap.cmd")
        File.WriteAllLines(script, lines, Text.Encoding.ASCII)
        Dim psi As New ProcessStartInfo(Path.Combine(sys, "cmd.exe"), "/d /c """ & script & """") With {.CreateNoWindow = True, .UseShellExecute = False, .WorkingDirectory = sys}
        ' paths go in environment variables: a .cmd file is read in the OEM code page and would break non-ASCII folder names
        psi.Environment("BB_PING") = Path.Combine(sys, "ping.exe")
        psi.Environment("BB_NEW") = folder.TrimEnd("\"c)
        psi.Environment("BB_APP") = app.TrimEnd("\"c)
        Process.Start(psi)
    End Sub
End Module
