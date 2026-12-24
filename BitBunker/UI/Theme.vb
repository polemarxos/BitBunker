Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Runtime.InteropServices
Imports System.Windows.Forms
Imports Microsoft.Win32

''' <summary>Colours, fonts and drawing helpers. Sizes are written for 100 % and go through Px().</summary>
Public Module Theme

    <DllImport("uxtheme.dll", CharSet:=CharSet.Unicode)>
    Private Function SetWindowTheme(hWnd As IntPtr, app As String, ids As String) As Integer
    End Function
    <DllImport("dwmapi.dll")>
    Private Function DwmSetWindowAttribute(hwnd As IntPtr, attr As Integer, ByRef value As Integer, size As Integer) As Integer
    End Function

    Public Property IsDark As Boolean
    Private _scale As Single = 0
    ''' <summary>The self-test looks at the windows at 150 % and 200 % too, without changing Windows' own setting.</summary>
    Friend ReadOnly Extra As Single = If(Single.TryParse(Environment.GetEnvironmentVariable("BITBUNKER_TEST_SCALE"), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, Nothing), Single.Parse(Environment.GetEnvironmentVariable("BITBUNKER_TEST_SCALE"), Globalization.CultureInfo.InvariantCulture), 1.0F)

    Public Sub Init(setting As Integer)
        IsDark = setting = 2 OrElse (setting = 0 AndAlso WindowsIsDark())
    End Sub

    Private Function WindowsIsDark() As Boolean
        Try
            Using k = Registry.CurrentUser.OpenSubKey("Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")
                Dim v = k?.GetValue("AppsUseLightTheme")
                Return TypeOf v Is Integer AndAlso CInt(v) = 0
            End Using
        Catch
            Return False
        End Try
    End Function

    Public Function Px(n As Integer) As Integer
        If _scale = 0 Then
            Using g = Graphics.FromHwnd(IntPtr.Zero)
                _scale = g.DpiX / 96.0F * Extra
            End Using
        End If
        Return CInt(Math.Round(n * _scale))
    End Function

    Private Function Pick(light As Integer, dark As Integer) As Color
        Return Color.FromArgb(&HFF000000 Or If(IsDark, dark, light))
    End Function

    Public ReadOnly Property Back As Color
        Get
            Return Pick(&HF4F6FA, &H14171D)
        End Get
    End Property
    Public ReadOnly Property Surface As Color
        Get
            Return Pick(&HFFFFFF, &H1D2129)
        End Get
    End Property
    Public ReadOnly Property Field As Color
        Get
            Return Pick(&HFFFFFF, &H161A21)
        End Get
    End Property
    Public ReadOnly Property Fore As Color
        Get
            Return Pick(&H1A2230, &HE9EDF4)
        End Get
    End Property
    Public ReadOnly Property Muted As Color
        Get
            Return Pick(&H596579, &H9DA8BA)
        End Get
    End Property
    Public ReadOnly Property Line As Color
        Get
            Return Pick(&HDCE1EA, &H313845)
        End Get
    End Property
    ''' <summary>Edge of a field or button: darker than Line, so it can be seen clearly.</summary>
    Public ReadOnly Property Edge As Color
        Get
            Return Pick(&HB9C2D0, &H4A5366)
        End Get
    End Property
    Public ReadOnly Property Accent As Color
        Get
            Return Pick(&H2450AE, &HF0B544)
        End Get
    End Property
    Public ReadOnly Property OnAccent As Color
        Get
            Return Pick(&HFFFFFF, &H231803)
        End Get
    End Property
    Public ReadOnly Property AccentSoft As Color
        Get
            Return Pick(&HE6EDFB, &H342C1B)
        End Get
    End Property
    Public ReadOnly Property Hover As Color
        Get
            Return Pick(&HEEF2F8, &H282E39)
        End Get
    End Property
    Public ReadOnly Property Good As Color
        Get
            Return Pick(&H16794A, &H5BD196)
        End Get
    End Property
    Public ReadOnly Property Warn As Color
        Get
            Return Pick(&H935C00, &HF2BE5C)
        End Get
    End Property
    Public ReadOnly Property Danger As Color
        Get
            Return Pick(&HBE2F2F, &HF07C7C)
        End Get
    End Property
    ' the sidebar is navy in both themes
    Public ReadOnly SideBack As Color = Color.FromArgb(17, 31, 66)
    Public ReadOnly SideHover As Color = Color.FromArgb(30, 47, 90)
    Public ReadOnly SideSelected As Color = Color.FromArgb(40, 62, 116)
    Public ReadOnly SideText As Color = Color.FromArgb(222, 230, 246)
    Public ReadOnly SideMuted As Color = Color.FromArgb(152, 170, 208)
    Public ReadOnly Gold As Color = Color.FromArgb(242, 184, 72)

    Public ReadOnly Body As New Font("Segoe UI", 9.75F * Extra)
    Public ReadOnly Small As New Font("Segoe UI", 9.0F * Extra)
    Public ReadOnly Bold As New Font("Segoe UI Semibold", 9.75F * Extra)
    Public ReadOnly Section As New Font("Segoe UI Semibold", 11.25F * Extra)
    Public ReadOnly Title As New Font("Segoe UI Semibold", 18.0F * Extra)

    Public Sub TitleBar(f As Form)
        Try
            Dim v = If(IsDark, 1, 0)
            Dim unused = DwmSetWindowAttribute(f.Handle, 20, v, 4)
        Catch
        End Try
    End Sub

    Public Sub ScrollBars(c As Control)
        Dim apply = Sub()
                        Try
                            Dim unused = SetWindowTheme(c.Handle, If(IsDark, "DarkMode_Explorer", "Explorer"), Nothing)
                        Catch
                        End Try
                    End Sub
        AddHandler c.HandleCreated, Sub() apply()
        If c.IsHandleCreated Then apply()
    End Sub

    Public Function Round(r As RectangleF, radius As Single) As GraphicsPath
        Dim p As New GraphicsPath(), d = radius * 2
        p.AddArc(r.X, r.Y, d, d, 180, 90)
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90)
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90)
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90)
        p.CloseFigure()
        Return p
    End Function

    Public Sub FillRound(g As Graphics, r As RectangleF, radius As Single, fill As Color, Optional edge_ As Color = Nothing, Optional width As Single = 1)
        g.SmoothingMode = SmoothingMode.AntiAlias
        Using p = Round(r, radius)
            Using b As New SolidBrush(fill)
                g.FillPath(b, p)
            End Using
            If Not edge_.IsEmpty Then
                Using pen_ As New Pen(edge_, width)
                    g.DrawPath(pen_, p)
                End Using
            End If
        End Using
    End Sub

    Public Function Mix(a As Color, b As Color, amount As Double) As Color
        Return Color.FromArgb(CInt(a.R + (CInt(b.R) - a.R) * amount), CInt(a.G + (CInt(b.G) - a.G) * amount), CInt(a.B + (CInt(b.B) - a.B) * amount))
    End Function

    Public Function AppIcon(size As Integer) As Icon
        Return New Icon(GetType(Theme).Assembly.GetManifestResourceStream("app.ico"), size, size)
    End Function

    ''' <summary>The app's own line icons on a 24 x 24 grid, so they look the same on every Windows version.</summary>
    Public Sub Glyph(g As Graphics, name As String, r As RectangleF, color_ As Color)
        Dim state = g.Save()
        g.SmoothingMode = SmoothingMode.AntiAlias
        g.TranslateTransform(r.X, r.Y)
        g.ScaleTransform(r.Width / 24.0F, r.Height / 24.0F)
        Using p As New Pen(color_, 1.8F) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}, b As New SolidBrush(color_)
            Select Case name
                Case "lock", "unlock"
                    g.DrawPath(p, Round(New RectangleF(5, 10.5F, 14, 10), 2))
                    If name = "lock" Then
                        g.DrawArc(p, 8, 3.5F, 8, 8, 180, 180)
                        g.DrawLine(p, 8, 7.5F, 8, 10.5F) : g.DrawLine(p, 16, 7.5F, 16, 10.5F)
                    Else
                        g.DrawArc(p, 8, 2.5F, 8, 8, 180, 160)
                        g.DrawLine(p, 8, 6.5F, 8, 10.5F)
                    End If
                    g.FillEllipse(b, 10.6F, 14.1F, 2.8F, 2.8F)
                Case "drive"
                    g.DrawPath(p, Round(New RectangleF(3, 13, 18, 7), 2))
                    g.DrawLines(p, {New PointF(3.4F, 13.6F), New PointF(6.5F, 5), New PointF(17.5F, 5), New PointF(20.6F, 13.6F)})
                    g.FillEllipse(b, 16, 15.4F, 2.2F, 2.2F)
                Case "gear"
                    g.DrawEllipse(p, 8.6F, 8.6F, 6.8F, 6.8F)
                    For i = 0 To 7
                        Dim a = i * Math.PI / 4
                        g.DrawLine(p, 12 + CSng(Math.Cos(a) * 6.6), 12 + CSng(Math.Sin(a) * 6.6), 12 + CSng(Math.Cos(a) * 9.2), 12 + CSng(Math.Sin(a) * 9.2))
                    Next
                    g.DrawEllipse(p, 5.4F, 5.4F, 13.2F, 13.2F)
                Case "folder"
                    g.DrawPolygon(p, {New PointF(3, 6), New PointF(9.5F, 6), New PointF(11.5F, 8.5F), New PointF(21, 8.5F), New PointF(21, 19), New PointF(3, 19)})
                Case "file"
                    g.DrawPolygon(p, {New PointF(6, 3), New PointF(14, 3), New PointF(18, 7), New PointF(18, 21), New PointF(6, 21)})
                    g.DrawLines(p, {New PointF(14, 3), New PointF(14, 7), New PointF(18, 7)})
                Case "eye", "eyeoff"
                    g.DrawBezier(p, 2.5F, 12, 7, 4.5F, 17, 4.5F, 21.5F, 12)
                    g.DrawBezier(p, 2.5F, 12, 7, 19.5F, 17, 19.5F, 21.5F, 12)
                    g.DrawEllipse(p, 9, 9, 6, 6)
                    If name = "eyeoff" Then g.DrawLine(p, 4.5F, 19.5F, 19.5F, 4.5F)
                Case "plus"
                    g.DrawLine(p, 12, 5, 12, 19) : g.DrawLine(p, 5, 12, 19, 12)
                Case "more"
                    For Each x In {4.5F, 10.6F, 16.7F}
                        g.FillEllipse(b, x, 10.6F, 2.8F, 2.8F)
                    Next
                Case "check"
                    g.DrawLines(p, {New PointF(5, 12.5F), New PointF(10, 17.5F), New PointF(19, 7)})
                Case "warn"
                    g.DrawPolygon(p, {New PointF(12, 3.5F), New PointF(21.5F, 20), New PointF(2.5F, 20)})
                    g.DrawLine(p, 12, 9.5F, 12, 14) : g.FillEllipse(b, 10.9F, 16, 2.2F, 2.2F)
                Case "info"
                    g.DrawEllipse(p, 3, 3, 18, 18)
                    g.DrawLine(p, 12, 11, 12, 16.5F) : g.FillEllipse(b, 10.9F, 6.8F, 2.2F, 2.2F)
                Case "in", "out"
                    g.DrawLines(p, {New PointF(4, 14), New PointF(4, 20), New PointF(20, 20), New PointF(20, 14)})
                    g.DrawLine(p, 12, 4, 12, 15)
                    If name = "in" Then
                        g.DrawLines(p, {New PointF(7.5F, 10.5F), New PointF(12, 15), New PointF(16.5F, 10.5F)})
                    Else
                        g.DrawLines(p, {New PointF(7.5F, 8.5F), New PointF(12, 4), New PointF(16.5F, 8.5F)})
                    End If
                Case "picture"
                    g.DrawPath(p, Round(New RectangleF(3, 4.5F, 18, 15), 2))
                    g.DrawEllipse(p, 14.2F, 7.6F, 2.8F, 2.8F)
                    g.DrawLines(p, {New PointF(3.6F, 17), New PointF(9, 10.5F), New PointF(13, 15), New PointF(15.5F, 12.8F), New PointF(20.4F, 17.4F)})
                Case "trash"
                    g.DrawLine(p, 4, 6.5F, 20, 6.5F) : g.DrawLine(p, 9.5F, 3.5F, 14.5F, 3.5F)
                    g.DrawLines(p, {New PointF(6, 6.5F), New PointF(7, 20.5F), New PointF(17, 20.5F), New PointF(18, 6.5F)})
                    g.DrawLine(p, 10, 10.5F, 10, 16.5F) : g.DrawLine(p, 14, 10.5F, 14, 16.5F)
                Case "up"
                    g.DrawLine(p, 12, 5, 12, 19) : g.DrawLines(p, {New PointF(6, 11), New PointF(12, 5), New PointF(18, 11)})
                Case "bell"
                    g.DrawBezier(p, 5.5F, 17, 7.5F, 14, 6.5F, 6, 12, 5.5F)
                    g.DrawBezier(p, 18.5F, 17, 16.5F, 14, 17.5F, 6, 12, 5.5F)
                    g.DrawLine(p, 4.5F, 17, 19.5F, 17)
                    g.DrawLine(p, 12, 3.2F, 12, 5.5F)
                    g.DrawArc(p, 9.8F, 17.5F, 4.4F, 3.6F, 0, 180)
                Case "down"
                    g.DrawLines(p, {New PointF(7, 10), New PointF(12, 15), New PointF(17, 10)})
            End Select
        End Using
        g.Restore(state)
    End Sub
End Module
