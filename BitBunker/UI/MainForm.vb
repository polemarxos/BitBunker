Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms
Imports Microsoft.Win32

Public Class MainForm
    Inherits Form

    Private _side As Panel
    Private _host As Panel
    Private _nav As New List(Of NavButton)
    Private _pages As New List(Of Page)
    Private _current As Integer = 0
    Private ReadOnly _tray As New NotifyIcon With {.Text = "BitBunker"}
    Private ReadOnly _timer As New Timer With {.Interval = 15000}
    Private _quitting As Boolean

    Public Sub New()
        Text = "BitBunker"
        AutoScaleMode = AutoScaleMode.None
        Icon = Theme.AppIcon(32)
        StartPosition = FormStartPosition.CenterScreen
        Dim area = Screen.PrimaryScreen.WorkingArea
        Size = New Size(Math.Min(Px(1120), area.Width), Math.Min(Px(800), area.Height))
        MinimumSize = New Size(Math.Min(Px(820), area.Width), Math.Min(Px(520), area.Height))
        Build()
        _tray.Icon = Theme.AppIcon(16)
        AddHandler _tray.DoubleClick, Sub() Restore()
        AddHandler Session.Changed, AddressOf SessionChanged
        AddHandler _timer.Tick, Sub() Session.LockIdle(AppSettings.Current.IdleMinutes)
        _timer.Start()
        AddHandler SystemEvents.PowerModeChanged, AddressOf PowerChanged
        AddHandler SystemEvents.SessionSwitch, AddressOf WindowsLocked
    End Sub

    ''' <summary>Makes everything in the window, also again after a change of language or colours.</summary>
    Private Sub Build()
        SuspendLayout()
        Dim old = Controls.Cast(Of Control)().ToArray()
        Controls.Clear()
        For Each c In old
            c.Dispose()
        Next
        _nav.Clear()
        _pages.Clear()
        BackColor = Theme.Back
        Font = Theme.Body
        _host = New Panel With {.Dock = DockStyle.Fill, .BackColor = Theme.Back}
        _side = New Panel With {.Dock = DockStyle.Left, .BackColor = Theme.SideBack}

        Dim logo As New PictureBox With {.Image = Theme.AppIcon(64).ToBitmap(), .SizeMode = PictureBoxSizeMode.Zoom, .Bounds = New Rectangle(Px(20), Px(22), Px(40), Px(40))}
        Dim name_ As New SideLabel("BitBunker", New Font("Segoe UI Semibold", 14.0F * Theme.Extra), Color.White) With {.Location = New Point(Px(70), Px(20))}
        Dim sub_ As New SideLabel(Tr("Folder encryption"), Theme.Small, Theme.SideMuted) With {.Location = New Point(Px(70), Px(20) + name_.Height)}
        _side.Controls.AddRange({logo, name_, sub_})
        Dim lockPage_ As New LockPage(), unlock_ As New UnlockPage(), vaults_ As New VaultsPage(), hide_ As New HidePage(), settings_ As New SettingsPage()
        AddHandler settings_.LookChanged, Sub() BeginInvoke(Sub() ChangeLook())
        AddNav(Tr("Lock a folder"), "lock", lockPage_)
        AddNav(Tr("Unlock"), "unlock", unlock_)
        AddNav(Tr("Hidden drives"), "drive", vaults_)
        AddNav(Tr("Hide in a photo"), "picture", hide_)
        AddNav(Tr("Settings"), "gear", settings_)
        Dim w = Px(220)
        For Each b In _nav
            w = Math.Max(w, TextRenderer.MeasureText(b.Text, b.Font).Width + Px(44) + Px(38) + Px(24))
        Next
        w = Math.Max(w, Px(70) + sub_.Width + Px(18))
        _side.Width = w
        Dim y = Px(92)
        For Each b In _nav
            b.SetBounds(Px(12), y, w - Px(24), Px(44))
            y += Px(48)
        Next
        Controls.Add(_host)
        Controls.Add(_side)
        ResumeLayout()
        Go(_current)
        SessionChanged()
        If IsHandleCreated Then Theme.TitleBar(Me)

        Dim menu = Menus.Make()
        Menus.Add(menu, Tr("Open BitBunker"), Sub() Restore())
        Menus.Add(menu, Tr("Lock all drives"), Sub() Session.LockAll(Me, ask:=True))
        Menus.Add(menu, Tr("Exit"), Sub()
                                        Restore()
                                        Close()
                                    End Sub)
        _tray.ContextMenuStrip = menu
    End Sub

    Private Class SideLabel
        Inherits TextLine
        Private ReadOnly _c As Color
        Public Sub New(text As String, font_ As Font, color_ As Color)
            MyBase.New(text, font_)
            _c = color_
        End Sub
        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, _c, TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix)
        End Sub
    End Class

    Private Sub AddNav(text_ As String, glyph_ As String, page_ As Page)
        Dim b As New NavButton(text_, glyph_), index = _nav.Count
        AddHandler b.Click, Sub() Go(index)
        _nav.Add(b)
        _side.Controls.Add(b)
        page_.Visible = False
        _pages.Add(page_)
        _host.Controls.Add(page_)
    End Sub

    Friend Sub Go(index As Integer)
        _current = index
        For i = 0 To _pages.Count - 1
            _nav(i).Selected = i = index
            _pages(i).Visible = i = index
        Next
        _pages(index).Entered()
        _pages(index).Arrange()
    End Sub

    Friend ReadOnly Property PageAt(index As Integer) As Page
        Get
            Return _pages(index)
        End Get
    End Property

    Private Function PageBusy() As Boolean
        Return _pages.Any(Function(p) p.IsBusy)
    End Function

    Friend Sub ChangeLook()
        If PageBusy() Then
            AskDialog.Tell(Me, Tr("One moment"), Tr("The new look appears the next time you start BitBunker, because a job is running."))
            Return
        End If
        Lang.Init(AppSettings.Current.Language)
        Theme.Init(AppSettings.Current.Theme)
        Build()
    End Sub

    ''' <summary>A .vault file given on the command line ("Open with").</summary>
    Public Sub OpenArgument(file_ As String)
        If VaultStore.IsVault(file_) Then
            Go(2)
            DirectCast(_pages(2), VaultsPage).AddExisting(file_)
        ElseIf Directory.Exists(file_) Then
            Go(0)
            DirectCast(_pages(0), LockPage).Choose(file_)
        ElseIf File.Exists(file_) Then
            Go(1)
            DirectCast(_pages(1), UnlockPage).Choose(file_)
        End If
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me)
    End Sub

    Private Sub SessionChanged()
        If _nav.Count < 3 Then Return
        _nav(2).Badge = Session.Count
        _nav(2).Invalidate()
        _tray.Text = If(Session.Count = 0, "BitBunker", Tr("BitBunker: {0} open", Session.Count))
        If Not Visible AndAlso Session.Count = 0 AndAlso _tray.Visible AndAlso Not _quitting Then _tray.Text = "BitBunker"
    End Sub

    Private Sub Restore()
        Show()
        If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
        Activate()
        _tray.Visible = False
    End Sub

    Private Sub AutoLock(reason As String)
        Dim before = Session.Count
        If before = 0 Then Return
        Log.Write("Automatic locking: " & reason)
        Dim left_ = Session.LockAll(Nothing, ask:=False)
        If left_ > 0 Then
            _tray.Visible = True
            _tray.ShowBalloonTip(8000, "BitBunker", Tr("{0} vaults stayed open, because files in them are in use.", left_), ToolTipIcon.Warning)
        End If
    End Sub

    Private Sub PowerChanged(sender As Object, e As PowerModeChangedEventArgs)
        If e.Mode <> PowerModes.Suspend OrElse Not AppSettings.Current.LockOnSleep OrElse IsDisposed Then Return
        If InvokeRequired Then Invoke(Sub() AutoLock("sleep")) Else AutoLock("sleep")
    End Sub

    Private Sub WindowsLocked(sender As Object, e As SessionSwitchEventArgs)
        If e.Reason <> SessionSwitchReason.SessionLock OrElse Not AppSettings.Current.LockOnWinLock OrElse IsDisposed Then Return
        If InvokeRequired Then Invoke(Sub() AutoLock("Windows was locked")) Else AutoLock("Windows was locked")
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        MyBase.OnFormClosing(e)
        If e.CloseReason = CloseReason.WindowsShutDown OrElse e.CloseReason = CloseReason.TaskManagerClosing Then
            Session.LockAll(Nothing, ask:=False, force:=True)
            Return
        End If
        If PageBusy() Then
            e.Cancel = True
            AskDialog.Tell(Me, Tr("A job is still running"), Tr("Wait for it to finish, or cancel it first."))
            Return
        End If
        If Session.Count > 0 Then
            If AskDialog.Ask(Me, Tr("Some vaults are open"), Tr("Lock them and exit, or keep BitBunker next to the clock with the vaults open?"), Tr("Lock and exit"), Tr("Keep them open")) Then
                If Session.LockAll(Me, ask:=True) > 0 Then e.Cancel = True
            Else
                e.Cancel = True
                Hide()
                _tray.Visible = True
                _tray.ShowBalloonTip(4000, "BitBunker", Tr("BitBunker is here. Double-click to open it."), ToolTipIcon.Info)
            End If
        End If
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        _quitting = True
        _timer.Stop()
        RemoveHandler Session.Changed, AddressOf SessionChanged
        RemoveHandler SystemEvents.PowerModeChanged, AddressOf PowerChanged
        RemoveHandler SystemEvents.SessionSwitch, AddressOf WindowsLocked
        _tray.Visible = False
        _tray.Dispose()
        MyBase.OnFormClosed(e)
    End Sub
End Class
