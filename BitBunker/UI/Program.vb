Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms

Public Module Program

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Function RegisterWindowMessage(name As String) As Integer
    End Function
    <DllImport("user32.dll")>
    Private Function PostMessage(hWnd As IntPtr, message As Integer, w As IntPtr, l As IntPtr) As Boolean
    End Function
    <DllImport("user32.dll")>
    Private Function AllowSetForegroundWindow(process As Integer) As Boolean
    End Function

    ''' <summary>Sent by a second start of the app: the first one shows its window.</summary>
    Public ReadOnly ShowMessage As Integer = RegisterWindowMessage("BitBunker_Show")

    <STAThread>
    Public Function Main(args As String()) As Integer
        Application.SetHighDpiMode(HighDpiMode.SystemAware)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        ' hidden: checks the app by itself (used before every release)
        AppSettings.ChooseFolder()
        ' from the uninstaller: take away what BitBunker put in Windows
        If args.Length = 1 AndAlso args(0) = "--uninstall" Then
            Startup.Turn(False)
            Return 0
        End If
        If args.Length >= 2 AndAlso args(0) = "--selftest" Then Return SelfTest.Run(args(1), args.Skip(2).ToArray())

        If args.Length = 4 AndAlso args(0) = "--selftest-hold" Then Return SelfTest.Hold(args(1), args(2), args(3))

        Dim first As Boolean
        Using single_ As New Mutex(True, "BitBunker_SingleInstance", first)
            If Not first Then
                If Not args.Contains("--tray") Then
                    AllowSetForegroundWindow(-1)
                    PostMessage(New IntPtr(&HFFFF), ShowMessage, IntPtr.Zero, IntPtr.Zero)      ' to all windows; only ours knows it
                End If
                Return 0
            End If
            AddHandler Application.ThreadException, Sub(s, e) Unexpected(e.Exception)
            AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) Log.Write("Unexpected error", TryCast(e.ExceptionObject, Exception), True)
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
            Lang.Init(AppSettings.Current.Language)
            Theme.Init(AppSettings.Current.Theme)
            Log.Write("Started BitBunker " & GetType(Program).Assembly.GetName().Version.ToString(3))
            Startup.Refresh()
            Dim form As New MainForm(startHidden:=args.Contains("--tray"))
            If args.Length > 0 AndAlso Not args(0).StartsWith("--") Then AddHandler form.Shown, Sub() form.OpenArgument(args(0))
            If args.Contains("--updated") Then
                Log.Write("Updated to " & Updater.CurrentVersion().ToString())
                AddHandler form.Shown, Sub() form.BeginInvoke(Sub() AskDialog.Tell(form, Tr("BitBunker is updated"), Tr("You now have version {0}. Your vaults are locked; open them again with their password.", Updater.CurrentVersion().ToString())))
            Else
                AddHandler form.Shown, Sub() form.CheckForUpdate()
            End If
            If args.Contains("--tray") Then form.CheckForUpdate()
            Application.Run(form)
            Session.LockAll(Nothing, ask:=False, force:=True)
        End Using
        Return 0
    End Function

    Private _showing As Boolean
    Private Sub Unexpected(ex As Exception)
        Log.Write("Unexpected error", ex, True)
        If _showing Then Return
        _showing = True
        Try
            AskDialog.Tell(Form.ActiveForm, Tr("Something went wrong"), ex.Message & vbLf & Tr("Details are in the log (Settings, Copy the log)."))
        Finally
            _showing = False
        End Try
    End Sub
End Module
