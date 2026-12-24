Imports System.Collections.Generic
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Windows.Forms
Imports Microsoft.Win32

''' <summary>Starting together with Windows: the usual entry of this Windows user in the registry, no administrator needed.</summary>
Public Module Startup
    Private Const RunKey As String = "Software\Microsoft\Windows\CurrentVersion\Run"
    ' here Windows keeps what the user switched off in the Task Manager
    Private Const ApprovedKey As String = "Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"
    Private Const Name As String = "BitBunker"

    Private Function Command() As String
        Return """" & Environment.ProcessPath & """ --tray"
    End Function

    Public Function IsOn() As Boolean
        Try
            Using run = Registry.CurrentUser.OpenSubKey(RunKey), approved = Registry.CurrentUser.OpenSubKey(ApprovedKey)
                If TryCast(run?.GetValue(Name), String) = "" Then Return False
                Dim state = TryCast(approved?.GetValue(Name), Byte())
                Return state Is Nothing OrElse state.Length = 0 OrElse (state(0) And 1) = 0
            End Using
        Catch ex As Exception
            Log.Write("Could not read the startup entry", ex)
            Return False
        End Try
    End Function

    Public Sub Turn(on_ As Boolean)
        Using run = Registry.CurrentUser.CreateSubKey(RunKey), approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable:=True)
            If on_ Then run.SetValue(Name, Command()) Else run.DeleteValue(Name, False)
            approved?.DeleteValue(Name, False)
        End Using
    End Sub

    ''' <summary>The app was moved to another folder: the entry follows it.</summary>
    Public Sub Refresh()
        Try
            Using run = Registry.CurrentUser.OpenSubKey(RunKey, writable:=True)
                Dim old = TryCast(run?.GetValue(Name), String)
                If old <> "" AndAlso old <> Command() Then run.SetValue(Name, Command())
            End Using
        Catch ex As Exception
            Log.Write("Could not update the startup entry", ex)
        End Try
    End Sub
End Module

''' <summary>The key combination that locks everything, also while another program is in front.</summary>
Public Module LockKey
    Public Const Message As Integer = &H312
    Private Const Id As Integer = 1
    Private _window As IntPtr

    <DllImport("user32.dll", SetLastError:=True)>
    Private Function RegisterHotKey(hWnd As IntPtr, id As Integer, modifiers As UInteger, key As UInteger) As Boolean
    End Function
    <DllImport("user32.dll")>
    Private Function UnregisterHotKey(hWnd As IntPtr, id As Integer) As Boolean
    End Function

    Public Function Choices() As List(Of KeyValuePair(Of String, String))
        Return {"", "Ctrl+Alt+L", "Ctrl+Shift+L", "Ctrl+Alt+K", "Ctrl+Alt+F12", "Pause"}.Select(Function(k) KeyValuePair.Create(k, If(k = "", Tr("Off"), k))).ToList()
    End Function

    ''' <summary>False when another program already has this combination.</summary>
    Public Property Works As Boolean = True

    Public Sub Attach(window As IntPtr)
        _window = window
        Apply()
    End Sub

    Public Sub Apply()
        UnregisterHotKey(_window, Id)
        Works = True
        Dim modifiers = &H4000UI, key = Keys.None          ' &H4000: holding the keys down does not repeat
        For Each part In If(AppSettings.Current.LockKey, "").Split("+"c, StringSplitOptions.RemoveEmptyEntries)
            Select Case part
                Case "Alt" : modifiers = modifiers Or 1UI
                Case "Ctrl" : modifiers = modifiers Or 2UI
                Case "Shift" : modifiers = modifiers Or 4UI
                Case Else : If Not [Enum].TryParse(part, key) Then key = Keys.None
            End Select
        Next
        If key = Keys.None Then Return
        Works = RegisterHotKey(_window, Id, modifiers, CUInt(key))
        If Not Works Then Log.Write("The lock key " & AppSettings.Current.LockKey & " is taken by another program")
    End Sub
End Module
