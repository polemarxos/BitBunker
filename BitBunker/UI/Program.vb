Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms

Public Module Program

    <DllImport("user32.dll")>
    Private Function ShowWindow(hWnd As IntPtr, command As Integer) As Boolean
    End Function
    <DllImport("user32.dll")>
    Private Function SetForegroundWindow(hWnd As IntPtr) As Boolean
    End Function
    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Function FindWindow(className As String, title As String) As IntPtr
    End Function

    <STAThread>
    Public Function Main(args As String()) As Integer
        Application.SetHighDpiMode(HighDpiMode.SystemAware)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        ' hidden: checks the app by itself (used before every release)
        If args.Length >= 2 AndAlso args(0) = "--selftest" Then Return SelfTest.Run(args(1), args.Skip(2).ToArray())

        If args.Length = 4 AndAlso args(0) = "--selftest-hold" Then Return SelfTest.Hold(args(1), args(2), args(3))

        Dim first As Boolean
        Using single_ As New Mutex(True, "BitBunker_SingleInstance", first)
            If Not first Then
                Dim w = FindWindow(Nothing, "BitBunker")
                If w <> IntPtr.Zero Then
                    ShowWindow(w, 9)
                    SetForegroundWindow(w)
                End If
                Return 0
            End If
            AddHandler Application.ThreadException, Sub(s, e) Unexpected(e.Exception)
            AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) Log.Write("Unexpected error", TryCast(e.ExceptionObject, Exception), True)
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
            Lang.Init(AppSettings.Current.Language)
            Theme.Init(AppSettings.Current.Theme)
            Log.Write("Started BitBunker " & GetType(Program).Assembly.GetName().Version.ToString(3))
            Dim form As New MainForm()
            If args.Length > 0 Then AddHandler form.Shown, Sub() form.OpenArgument(args(0))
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
