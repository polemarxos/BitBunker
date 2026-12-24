Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms

''' <summary>A control whose height depends on the width it gets.</summary>
Public Interface IFlexible
    Function HeightFor(width As Integer) As Integer
End Interface

''' <summary>Text that wraps to the width it gets.</summary>
Public Class TextLine
    Inherits Control
    Implements IFlexible

    Private ReadOnly _color As Color
    Public Property OneLine As Boolean
    Private _own As Color = Color.Empty

    Public Sub New(text As String, Optional font_ As Font = Nothing, Optional muted As Boolean = False)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
        SetStyle(ControlStyles.Selectable, False)
        TabStop = False
        Font = If(font_, Theme.Body)
        _color = If(muted, Theme.Muted, Theme.Fore)
        BackColor = Color.Transparent
        Me.Text = text
        AccessibleRole = AccessibleRole.StaticText
        Size = TextRenderer.MeasureText(If(text = "", " ", text), Font)
    End Sub

    Public Sub Say(value As String, Optional color_ As Color = Nothing)
        _own = color_
        If Text <> value Then Text = value
        Invalidate()
        Relayout(Me)
    End Sub

    Private ReadOnly Property Flags As TextFormatFlags
        Get
            Return TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding Or If(OneLine, TextFormatFlags.SingleLine Or TextFormatFlags.PathEllipsis Or TextFormatFlags.VerticalCenter, TextFormatFlags.WordBreak)
        End Get
    End Property

    Public Function HeightFor(width As Integer) As Integer Implements IFlexible.HeightFor
        If OneLine OrElse Text = "" Then Return TextRenderer.MeasureText("Ag", Font).Height
        Return TextRenderer.MeasureText(Text, Font, New Size(Math.Max(20, width), Integer.MaxValue), Flags).Height + Px(1)
    End Function

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, If(_own.IsEmpty, _color, _own), Flags)
    End Sub
End Class

''' <summary>Puts its children under each other, all as wide as itself.</summary>
Public Class Stack
    Inherits Panel
    Implements IFlexible

    Public Property Gap As Integer = Px(10)

    Public Sub New(ParamArray items As Control())
        DoubleBuffered = True
        BackColor = Color.Transparent
        AddAll(items)
    End Sub

    Public Function AddAll(ParamArray items As Control()) As Stack
        Controls.AddRange(items)
        Return Me
    End Function

    ''' <summary>Extra space above one child.</summary>
    Public Shared Function Spaced(Of T As Control)(c As T, above As Integer) As T
        c.Margin = New Padding(0, Px(above), 0, 0)
        Return c
    End Function

    ' Visible is False while a parent is hidden, so hidden children are marked here instead
    Private ReadOnly _hidden As New HashSet(Of Control)
    Public Sub Show_(c As Control, visible_ As Boolean)
        Dim changed = If(visible_, _hidden.Remove(c), _hidden.Add(c))
        c.Visible = visible_
        If changed Then Relayout(Me)
    End Sub
    Public Function Shows(c As Control) As Boolean
        Return Not _hidden.Contains(c)
    End Function

    Friend Shared Function ChildHeight(c As Control, width As Integer) As Integer
        Dim f = TryCast(c, IFlexible)
        Return If(f Is Nothing, c.Height, f.HeightFor(width))
    End Function

    Private Function Arrange(width As Integer, place As Boolean) As Integer
        Dim inner = Math.Max(0, width - Padding.Horizontal), y = Padding.Top, first = True
        For Each c As Control In Controls
            If _hidden.Contains(c) Then Continue For
            If Not first Then y += Gap
            If c.Margin.Top > Px(4) Then y += c.Margin.Top
            Dim h = ChildHeight(c, inner)
            If place Then c.SetBounds(Padding.Left, y, inner, h)
            y += h
            first = False
        Next
        Return y + Padding.Bottom
    End Function

    Public Function HeightFor(width As Integer) As Integer Implements IFlexible.HeightFor
        Return Arrange(width, False)
    End Function

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        Arrange(ClientSize.Width, True)
    End Sub
End Class

''' <summary>Children next to each other; one of them (Fill) takes the space that is left.</summary>
Public Class Row
    Inherits Panel
    Implements IFlexible

    Public Property Gap As Integer = Px(8)
    Public Property Fill As Control
    ''' <summary>Without a Fill: push the children to the right.</summary>
    Public Property ToRight As Boolean

    Public Sub New(fill_ As Control, ParamArray items As Control())
        DoubleBuffered = True
        BackColor = Color.Transparent
        Fill = fill_
        Controls.AddRange(items)
    End Sub

    Private Function FillWidth(width As Integer) As Integer
        Dim others = Controls.Cast(Of Control)().Where(Function(c) c IsNot Fill)
        Return Math.Max(0, width - others.Sum(Function(c) c.Width + Gap))
    End Function

    Public Function HeightFor(width As Integer) As Integer Implements IFlexible.HeightFor
        If Fill Is Nothing Then Return Wrap(width, False)
        Dim fw = FillWidth(width)
        Return If(Controls.Count = 0, 0, Controls.Cast(Of Control)().Max(Function(c) Stack.ChildHeight(c, If(c Is Fill, fw, c.Width))))
    End Function

    ''' <summary>Without a Fill: what does not fit goes to the next line.</summary>
    Private Function Wrap(width As Integer, place As Boolean) As Integer
        Dim y = 0, first = 0
        While first < Controls.Count
            Dim last = first, used = Controls(first).Width
            While last + 1 < Controls.Count AndAlso used + Gap + Controls(last + 1).Width <= width
                last += 1
                used += Gap + Controls(last).Width
            End While
            Dim line = Controls.Cast(Of Control)().Skip(first).Take(last - first + 1).ToArray()
            Dim h = line.Max(Function(c) Stack.ChildHeight(c, c.Width)), x = If(ToRight, Math.Max(0, width - used), 0)
            If first > 0 Then y += Gap
            If place Then
                For Each c In line
                    Dim ch = Stack.ChildHeight(c, c.Width)
                    c.SetBounds(x, y + (h - ch) \ 2, c.Width, ch)
                    x += c.Width + Gap
                Next
            End If
            y += h
            first = last + 1
        End While
        Return y
    End Function

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        If Controls.Count = 0 Then Return
        If Fill Is Nothing Then
            Wrap(ClientSize.Width, True)
            Return
        End If
        Dim fw = FillWidth(ClientSize.Width), x = 0
        For Each c As Control In Controls
            Dim w = If(c Is Fill, fw, c.Width), h = Stack.ChildHeight(c, w)
            c.SetBounds(x, (ClientSize.Height - h) \ 2, w, h)
            x += w + Gap
        Next
    End Sub
End Class

''' <summary>A rounded box around a group.</summary>
Public Class Card
    Inherits Stack
    Public Property Tint As Color = Color.Empty
    Public Sub New(ParamArray items As Control())
        MyBase.New(items)
        Padding = New Padding(Px(20), Px(18), Px(20), Px(20))
        SetStyle(ControlStyles.ResizeRedraw, True)
    End Sub
    Protected Overrides Sub OnPaintBackground(e As PaintEventArgs)
        MyBase.OnPaintBackground(e)
        FillRound(e.Graphics, New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F), Px(10), If(Tint.IsEmpty, Theme.Surface, Theme.Mix(Theme.Surface, Tint, 0.1)), If(Tint.IsEmpty, Theme.Line, Theme.Mix(Theme.Line, Tint, 0.45)))
    End Sub
End Class

Public Enum Look
    Primary
    Normal
    Quiet
    Danger
End Enum

Public Class FlatButton
    Inherits Control
    Implements IButtonControl

    Public Property Look As Look
    Public Property GlyphName As String
    Private _hover, _down As Boolean
    ''' <summary>Where the text was really drawn, for the self-test.</summary>
    Friend TextLeft As Integer = Px(6)

    Public Sub New(text As String, Optional look_ As Look = Look.Normal, Optional glyph_ As String = "")
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or
                 ControlStyles.SupportsTransparentBackColor Or ControlStyles.Selectable, True)
        SetStyle(ControlStyles.StandardDoubleClick, False)
        BackColor = Color.Transparent
        Font = Theme.Bold
        Look = look_
        GlyphName = glyph_
        TabStop = True
        Cursor = Cursors.Hand
        AccessibleRole = AccessibleRole.PushButton
        Height = Px(38)
        Me.Text = text
        Fit()
    End Sub

    Public Sub Fit()
        Width = If(Text = "", Px(38), TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix).Width + Px(34) + If(GlyphName = "", 0, Px(24)))
    End Sub

    Public Property DialogResult As DialogResult Implements IButtonControl.DialogResult
    Public Sub NotifyDefault(value As Boolean) Implements IButtonControl.NotifyDefault
    End Sub
    Public Sub PerformClick() Implements IButtonControl.PerformClick
        If Enabled Then OnClick(EventArgs.Empty)
    End Sub

    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        _hover = True : Invalidate() : MyBase.OnMouseEnter(e)
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _hover = False : _down = False : Invalidate() : MyBase.OnMouseLeave(e)
    End Sub
    Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
        If e.Button = MouseButtons.Left Then
            _down = True : Focus() : Invalidate()
        End If
        MyBase.OnMouseDown(e)
    End Sub
    Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
        _down = False : Invalidate() : MyBase.OnMouseUp(e)
    End Sub
    Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
        MyBase.OnMouseClick(e)
    End Sub
    Protected Overrides Sub OnClick(e As EventArgs)
        Dim m = TryCast(e, MouseEventArgs)
        If m IsNot Nothing AndAlso m.Button <> MouseButtons.Left Then Return
        MyBase.OnClick(e)
    End Sub
    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Space OrElse e.KeyCode = Keys.Enter Then
            e.Handled = True
            OnClick(EventArgs.Empty)
        End If
    End Sub
    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Enter OrElse MyBase.IsInputKey(keyData)
    End Function
    Protected Overrides Sub OnGotFocus(e As EventArgs)
        Invalidate() : MyBase.OnGotFocus(e)
    End Sub
    Protected Overrides Sub OnLostFocus(e As EventArgs)
        Invalidate() : MyBase.OnLostFocus(e)
    End Sub
    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        Invalidate() : MyBase.OnEnabledChanged(e)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim back_ = Theme.Surface, fore_ = Theme.Fore, edge_ = Theme.Edge
        Select Case Look
            Case Look.Primary : back_ = Theme.Accent : fore_ = Theme.OnAccent : edge_ = Theme.Accent
            Case Look.Danger : back_ = Theme.Danger : fore_ = If(Theme.IsDark, Color.FromArgb(40, 8, 8), Color.White) : edge_ = Theme.Danger
            Case Look.Quiet : back_ = Color.Transparent : edge_ = Color.Empty
        End Select
        If Not Enabled Then
            back_ = If(Look = Look.Quiet, Color.Transparent, Theme.Mix(Theme.Surface, Theme.Line, 0.6)) : edge_ = If(Look = Look.Quiet, Color.Empty, Theme.Line)
            fore_ = Theme.Mix(Theme.Muted, Theme.Surface, 0.35)
        ElseIf _hover Then
            back_ = If(Look = Look.Primary OrElse Look = Look.Danger, Theme.Mix(back_, If(_down, Color.Black, Color.White), 0.13), If(_down, Theme.Line, Theme.Hover))
        End If
        Dim r As New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F)
        FillRound(e.Graphics, r, Px(7), back_, edge_)
        If Focused AndAlso ShowFocusCues Then
            Using p As New Pen(If(Look = Look.Primary OrElse Look = Look.Danger, fore_, Theme.Accent), Px(1) * 1.5F), path = Round(New RectangleF(Px(3), Px(3), Width - Px(7), Height - Px(7)), Px(5))
                e.Graphics.DrawPath(p, path)
            End Using
        End If
        Dim icon_ = Px(18)
        If Text = "" Then
            Glyph(e.Graphics, GlyphName, New RectangleF((Width - icon_) / 2.0F, (Height - icon_) / 2.0F, icon_, icon_), fore_)
            Return
        End If
        Dim flags = TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine
        If GlyphName = "" Then
            TextRenderer.DrawText(e.Graphics, Text, Font, New Rectangle(Px(6), 0, Width - Px(12), Height), fore_, flags Or TextFormatFlags.HorizontalCenter)
        Else
            ' without the ellipsis flag: with it an empty size measures next to nothing
            Dim tw = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix).Width
            TextLeft = Math.Max(Px(8), (Width - tw - Px(24)) \ 2) + Px(24)
            Dim x = Math.Max(Px(8), (Width - tw - Px(24)) \ 2)
            Glyph(e.Graphics, GlyphName, New RectangleF(x, (Height - icon_) / 2.0F, icon_, icon_), fore_)
            TextRenderer.DrawText(e.Graphics, Text, Font, New Rectangle(x + Px(24), 0, Width - x - Px(26), Height), fore_, flags)
        End If
    End Sub
End Class

''' <summary>A sidebar entry.</summary>
Public Class NavButton
    Inherits FlatButton
    Private _selected As Boolean
    Private _over As Boolean
    ''' <summary>A small number on the right (open drives).</summary>
    Public Property Badge As Integer
    Public Property Selected As Boolean
        Get
            Return _selected
        End Get
        Set(value As Boolean)
            _selected = value
            Invalidate()
        End Set
    End Property
    Public Sub New(text As String, glyph_ As String)
        MyBase.New(text, Look.Quiet, glyph_)
        Font = Theme.Body
        Height = Px(44)
        AccessibleRole = AccessibleRole.PageTab
    End Sub
    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        _over = True : MyBase.OnMouseEnter(e)
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _over = False : MyBase.OnMouseLeave(e)
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, r As New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F)
        If _selected OrElse _over Then FillRound(g, r, Px(8), If(_selected, Theme.SideSelected, Theme.SideHover))
        If Focused AndAlso ShowFocusCues Then
            Using p As New Pen(Theme.Gold, Px(1) * 1.5F), path = Round(New RectangleF(Px(2), Px(2), Width - Px(5), Height - Px(5)), Px(6))
                g.DrawPath(p, path)
            End Using
        End If
        Glyph(g, GlyphName, New RectangleF(Px(13), (Height - Px(20)) / 2.0F, Px(20), Px(20)), If(_selected, Theme.Gold, Theme.SideMuted))
        Dim right_ = Px(8)
        If Badge > 0 Then
            Dim s = Px(22)
            FillRound(g, New RectangleF(Width - s - Px(10), (Height - s) / 2.0F, s, s), s / 2.0F, Theme.Gold)
            TextRenderer.DrawText(g, Badge.ToString(), Theme.Small, New Rectangle(Width - s - Px(10), (Height - s) \ 2, s, s), Color.FromArgb(35, 24, 3), TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
            right_ = s + Px(16)
        End If
        TextRenderer.DrawText(g, Text, Font, New Rectangle(Px(44), 0, Width - Px(44) - right_, Height), If(_selected, Color.White, Theme.SideText), TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis)
    End Sub
End Class

''' <summary>Under the menu: a new version is ready. Click to see it in Settings and update.</summary>
Public Class UpdateNotice
    Inherits Control
    Private _over As Boolean
    Public Property Detail As String = ""
    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
        Cursor = Cursors.Hand
        TabStop = True
        AccessibleRole = AccessibleRole.PushButton
    End Sub
    Public Function HeightFor(width_ As Integer) As Integer
        Dim inner = width_ - Px(52) - Px(10)
        Return Px(12) + TextRenderer.MeasureText(Text, Theme.Bold, New Size(inner, 0), TextFormatFlags.WordBreak).Height +
               TextRenderer.MeasureText(Detail, Theme.Small, New Size(inner, 0), TextFormatFlags.WordBreak).Height + Px(14)
    End Function
    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        _over = True : Invalidate() : MyBase.OnMouseEnter(e)
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _over = False : Invalidate() : MyBase.OnMouseLeave(e)
    End Sub
    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space Then OnClick(EventArgs.Empty)
        MyBase.OnKeyDown(e)
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        Using back As New SolidBrush(If(_over, Theme.SideHover, Theme.SideBack)), edge As New Pen(Theme.Gold, Px(1) * 1.5F), path = Round(New RectangleF(Px(1), Px(1), Width - Px(3), Height - Px(3)), Px(8))
            g.FillPath(back, path)
            g.DrawPath(edge, path)
        End Using
        Dim s = Px(22)
        Glyph(g, "bell", New RectangleF(Px(14), Px(12), s, s), Theme.Gold)
        FillRound(g, New RectangleF(Px(14) + s - Px(6), Px(10), Px(8), Px(8)), Px(4), Theme.Danger)
        Dim inner = Width - Px(52) - Px(10)
        Dim top_ = TextRenderer.MeasureText(Text, Theme.Bold, New Size(inner, 0), TextFormatFlags.WordBreak).Height
        TextRenderer.DrawText(g, Text, Theme.Bold, New Rectangle(Px(52), Px(10), inner, top_), Color.White, TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
        TextRenderer.DrawText(g, Detail, Theme.Small, New Rectangle(Px(52), Px(10) + top_ + Px(2), inner, Height), Theme.SideText, TextFormatFlags.WordBreak Or TextFormatFlags.NoPrefix)
    End Sub
End Class

''' <summary>A text field with a clear edge, an optional button inside and Enter = go on.</summary>
Public Class Field
    Inherits Panel

    Public ReadOnly Property Box As New TextBox With {.BorderStyle = BorderStyle.None}
    Private ReadOnly _eye As FlatButton
    Public Event Accepted()

    Public Sub New(name_ As String, Optional password As Boolean = False)
        SetStyle(ControlStyles.ResizeRedraw Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.AllPaintingInWmPaint, True)
        BackColor = Color.Transparent
        Height = Px(38)
        Box.Font = Theme.Body
        Box.BackColor = Theme.Field
        Box.ForeColor = Theme.Fore
        Box.AccessibleName = name_
        Controls.Add(Box)
        If password Then
            Box.UseSystemPasswordChar = True
            Box.MaxLength = 1024
            _eye = New FlatButton("", Look.Quiet, "eye") With {.Size = New Size(Px(32), Px(30)), .TabStop = False, .AccessibleName = Tr("Show password")}
            AddHandler _eye.Click, Sub()
                                       Box.UseSystemPasswordChar = Not Box.UseSystemPasswordChar
                                       _eye.GlyphName = If(Box.UseSystemPasswordChar, "eye", "eyeoff")
                                       _eye.Invalidate()
                                       Box.Focus()
                                   End Sub
            Controls.Add(_eye)
        End If
        AddHandler Box.GotFocus, Sub() Invalidate()
        AddHandler Box.LostFocus, Sub() Invalidate()
        AddHandler Box.KeyDown, Sub(s, e)
                                    If e.KeyCode = Keys.Enter Then
                                        e.SuppressKeyPress = True
                                        RaiseEvent Accepted()
                                    End If
                                End Sub
        AddHandler MouseDown, Sub() Box.Focus()
        Cursor = Cursors.IBeam
    End Sub

    Public Property Value As String
        Get
            Return Box.Text
        End Get
        Set(value As String)
            Box.Text = value
            Box.SelectionStart = Box.TextLength
        End Set
    End Property

    ''' <summary>Empties a password field and hides it again.</summary>
    Public Sub Wipe()
        Box.Clear()
        If _eye IsNot Nothing Then
            Box.UseSystemPasswordChar = True
            _eye.GlyphName = "eye"
        End If
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        Dim right_ = Px(12)
        If _eye IsNot Nothing Then
            _eye.Location = New Point(Width - _eye.Width - Px(4), (Height - _eye.Height) \ 2)
            right_ = _eye.Width + Px(8)
        End If
        Box.SetBounds(Px(12), (Height - Box.Height) \ 2, Math.Max(10, Width - Px(12) - right_), Box.Height)
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim active = Box.Focused
        FillRound(e.Graphics, New RectangleF(1, 1, Width - 2.5F, Height - 2.5F), Px(7), If(Enabled, Theme.Field, Theme.Hover), If(active, Theme.Accent, Theme.Edge), If(active, Px(1) * 1.7F, 1))
    End Sub

    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        MyBase.OnEnabledChanged(e)
        Box.BackColor = If(Enabled, Theme.Field, Theme.Hover)
        Invalidate()
    End Sub
End Class

''' <summary>A tick box with text that can wrap.</summary>
Public Class Tick
    Inherits Control
    Implements IFlexible
    Private _checked As Boolean
    Public Event Changed()

    Public Sub New(text As String, Optional on_ As Boolean = False)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor Or ControlStyles.Selectable, True)
        SetStyle(ControlStyles.StandardDoubleClick, False)
        BackColor = Color.Transparent
        Font = Theme.Body
        Cursor = Cursors.Hand
        TabStop = True
        AccessibleRole = AccessibleRole.CheckButton
        Me.Text = text
        _checked = on_
    End Sub
    Public Property Checked As Boolean
        Get
            Return _checked
        End Get
        Set(value As Boolean)
            If _checked = value Then Return
            _checked = value
            Invalidate()
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1)
            RaiseEvent Changed()
        End Set
    End Property
    Protected Overrides Function CreateAccessibilityInstance() As AccessibleObject
        Return New TickAccessible(Me)
    End Function
    Private Class TickAccessible
        Inherits ControlAccessibleObject
        Private ReadOnly _t As Tick
        Public Sub New(t As Tick)
            MyBase.New(t)
            _t = t
        End Sub
        Public Overrides ReadOnly Property State As AccessibleStates
            Get
                Return MyBase.State Or If(_t.Checked, AccessibleStates.Checked, AccessibleStates.None)
            End Get
        End Property
    End Class
    Private Const Flags As TextFormatFlags = TextFormatFlags.WordBreak Or TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix
    Public Function HeightFor(width As Integer) As Integer Implements IFlexible.HeightFor
        Return Math.Max(Px(24), TextRenderer.MeasureText(Text, Font, New Size(Math.Max(20, width - Px(30)), Integer.MaxValue), Flags).Height + Px(4))
    End Function
    Protected Overrides Sub OnClick(e As EventArgs)
        Focus() : Checked = Not Checked : MyBase.OnClick(e)
    End Sub
    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Space Then Checked = Not Checked
    End Sub
    Protected Overrides Sub OnGotFocus(e As EventArgs)
        Invalidate() : MyBase.OnGotFocus(e)
    End Sub
    Protected Overrides Sub OnLostFocus(e As EventArgs)
        Invalidate() : MyBase.OnLostFocus(e)
    End Sub
    Protected Overrides Sub OnEnabledChanged(e As EventArgs)
        Invalidate() : MyBase.OnEnabledChanged(e)
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim s = Px(19), r As New RectangleF(1, Px(2), s, s)
        Dim fill_ = If(_checked, Theme.Accent, Theme.Field)
        If Not Enabled Then fill_ = Theme.Mix(fill_, Theme.Surface, 0.5)
        FillRound(e.Graphics, r, Px(4), fill_, If(_checked, fill_, Theme.Edge))
        If _checked Then Glyph(e.Graphics, "check", New RectangleF(r.X + Px(2), r.Y + Px(2), s - Px(4), s - Px(4)), Theme.OnAccent)
        If Focused AndAlso ShowFocusCues Then
            Using p As New Pen(Theme.Accent, Px(1) * 1.5F) With {.DashStyle = DashStyle.Dot}
                e.Graphics.DrawRectangle(p, Px(26), 1, Width - Px(28), Height - 3)
            End Using
        End If
        TextRenderer.DrawText(e.Graphics, Text, Font, New Rectangle(Px(30), Px(2), Width - Px(30), Height - Px(2)), If(Enabled, Theme.Fore, Theme.Muted), Flags)
    End Sub
End Class

''' <summary>A few choices in one bar.</summary>
Public Class Choices
    Inherits Row
    Private ReadOnly _items As New List(Of FlatButton)
    Public Event Changed(index As Integer)
    ''' <summary>Only shows the choice.</summary>
    Public Sub Mark(index As Integer)
        For i = 0 To _items.Count - 1
            _items(i).Look = If(i = index, Look.Primary, Look.Normal)
            _items(i).Invalidate()
        Next
    End Sub
    Public Sub Pick(index As Integer)
        _items(index).PerformClick()
    End Sub
    Public Sub New(selected As Integer, ParamArray names As String())
        MyBase.New(Nothing)
        Gap = Px(6)
        Height = Px(38)
        For i = 0 To names.Length - 1
            Dim index = i
            Dim b As New FlatButton(names(i), If(i = selected, Look.Primary, Look.Normal)) With {.AccessibleRole = AccessibleRole.RadioButton}
            AddHandler b.Click, Sub()
                                    If b.Look = Look.Primary Then Return
                                    Mark(index)
                                    RaiseEvent Changed(index)
                                End Sub
            _items.Add(b)
            Controls.Add(b)
        Next
    End Sub
End Class

''' <summary>A button that opens a list to choose from.</summary>
Public Class Picker
    Inherits FlatButton
    Private ReadOnly _options As Func(Of List(Of KeyValuePair(Of String, String)))
    Public Property Value As String
    Public Event Changed()
    Public Sub New(options As Func(Of List(Of KeyValuePair(Of String, String))), value_ As String, width_ As Integer)
        MyBase.New(" ", Look.Normal)
        Font = Theme.Body
        _options = options
        Width = Px(width_)
        Value = value_
        Text = If(options().Where(Function(o) o.Key = value_).Select(Function(o) o.Value).FirstOrDefault(), value_)
        AccessibleRole = AccessibleRole.ComboBox
    End Sub
    Protected Overrides Sub OnClick(e As EventArgs)
        Dim m = Menus.Make()
        For Each o In _options()
            Dim option_ = o
            Dim item = Menus.Add(m, o.Value, Sub()
                                                 Value = option_.Key : Text = option_.Value : Invalidate()
                                                 RaiseEvent Changed()
                                             End Sub)
            item.Checked = o.Key = Value
        Next
        m.Show(Me, New Point(0, Height))
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        FillRound(e.Graphics, New RectangleF(0.5F, 0.5F, Width - 1.5F, Height - 1.5F), Px(7), Theme.Field, If(Focused, Theme.Accent, Theme.Edge))
        TextRenderer.DrawText(e.Graphics, Text, Font, New Rectangle(Px(12), 0, Width - Px(38), Height), If(Enabled, Theme.Fore, Theme.Muted), TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis)
        Glyph(e.Graphics, "down", New RectangleF(Width - Px(28), (Height - Px(18)) / 2.0F, Px(18), Px(18)), Theme.Muted)
    End Sub
End Class

''' <summary>Big area to drop a folder on, or to click.</summary>
Public Class DropArea
    Inherits Control
    Private ReadOnly _glyph, _hint As String
    Private _over As Boolean
    Public Property Chosen As String = ""
    Public Property Detail As String = ""
    Public Event Dropped(path As String)

    Public Sub New(title As String, hint As String, glyph_ As String)
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor Or ControlStyles.Selectable, True)
        SetStyle(ControlStyles.StandardDoubleClick, False)
        BackColor = Color.Transparent
        Text = title
        _hint = hint
        _glyph = glyph_
        Height = Px(132)
        AllowDrop = True
        TabStop = True
        Cursor = Cursors.Hand
        AccessibleRole = AccessibleRole.PushButton
    End Sub
    Protected Overrides Sub OnDragEnter(e As DragEventArgs)
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then
            e.Effect = DragDropEffects.Copy : _over = True : Invalidate()
        End If
    End Sub
    Protected Overrides Sub OnDragLeave(e As EventArgs)
        _over = False : Invalidate()
    End Sub
    Protected Overrides Sub OnDragDrop(e As DragEventArgs)
        _over = False : Invalidate()
        Dim files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If files IsNot Nothing AndAlso files.Length > 0 Then RaiseEvent Dropped(files(0))
    End Sub
    Protected Overrides Sub OnMouseEnter(e As EventArgs)
        _over = True : Invalidate() : MyBase.OnMouseEnter(e)
    End Sub
    Protected Overrides Sub OnMouseLeave(e As EventArgs)
        _over = False : Invalidate() : MyBase.OnMouseLeave(e)
    End Sub
    Protected Overrides Sub OnGotFocus(e As EventArgs)
        Invalidate() : MyBase.OnGotFocus(e)
    End Sub
    Protected Overrides Sub OnLostFocus(e As EventArgs)
        Invalidate() : MyBase.OnLostFocus(e)
    End Sub
    Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
        MyBase.OnKeyDown(e)
        If e.KeyCode = Keys.Space OrElse e.KeyCode = Keys.Enter Then OnClick(EventArgs.Empty)
    End Sub
    Protected Overrides Function IsInputKey(keyData As Keys) As Boolean
        Return keyData = Keys.Enter OrElse MyBase.IsInputKey(keyData)
    End Function
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim g = e.Graphics, r As New RectangleF(1, 1, Width - 3, Height - 3)
        Dim hot = _over OrElse Focused
        FillRound(g, r, Px(10), If(_over, Theme.AccentSoft, Theme.Mix(Theme.Surface, Theme.Back, 0.6)))
        Using p As New Pen(If(hot, Theme.Accent, Theme.Edge), Px(1) * 1.5F), path = Round(r, Px(10))
            If Chosen = "" Then p.DashPattern = {4, 3}
            g.DrawPath(p, path)
        End Using
        Dim s = Px(34), first = If(Chosen = "", Text, Path.GetFileName(Chosen)), second_ = If(Chosen = "", _hint, Detail)
        If first = "" Then first = Chosen
        Dim h1 = TextRenderer.MeasureText("Ag", Theme.Section).Height, h2 = TextRenderer.MeasureText("Ag", Theme.Small).Height
        Dim y = (Height - s - Px(8) - h1 - Px(3) - h2) \ 2
        Glyph(g, _glyph, New RectangleF((Width - s) / 2.0F, y, s, s), Theme.Accent)
        Dim flags = TextFormatFlags.HorizontalCenter Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine
        TextRenderer.DrawText(g, first, Theme.Section, New Rectangle(Px(14), y + s + Px(8), Width - Px(28), h1), Theme.Fore, flags)
        TextRenderer.DrawText(g, second_, Theme.Small, New Rectangle(Px(14), y + s + Px(11) + h1, Width - Px(28), h2), Theme.Muted, flags)
    End Sub
End Class

''' <summary>Four bars and a word: how strong a password is.</summary>
Public Class StrengthBar
    Inherits Control
    Private _level As Integer = -1
    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
        SetStyle(ControlStyles.Selectable, False)
        TabStop = False
        BackColor = Color.Transparent
        Height = TextRenderer.MeasureText("Ag", Theme.Small).Height + Px(2)
    End Sub
    Public Sub Rate(password As String)
        _level = If(password = "", -1, Passwords.Strength(password))
        Text = Word()
        Invalidate()
    End Sub
    Private Function Word() As String
        Select Case _level
            Case -1 : Return Tr("At least {0} characters. A few random words work well.", Passwords.MinimumLength)
            Case 0 : Return Tr("Too short")
            Case 1 : Return Tr("Weak")
            Case 2 : Return Tr("Fair")
            Case 3 : Return Tr("Good")
            Case Else : Return Tr("Strong")
        End Select
    End Function
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Dim color_ = If(_level <= 1, Theme.Danger, If(_level = 2, Theme.Warn, Theme.Good)), x = 0
        If _level >= 0 Then
            For i = 1 To 4
                FillRound(e.Graphics, New RectangleF(x, (Height - Px(5)) / 2.0F, Px(38), Px(5)), Px(5) / 2.0F, If(i <= Math.Max(1, _level), color_, Theme.Line))
                x += Px(43)
            Next
            x += Px(6)
        End If
        TextRenderer.DrawText(e.Graphics, Word(), Theme.Small, New Rectangle(x, 0, Width - x, Height), If(_level < 0, Theme.Muted, color_), TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis)
    End Sub
End Class

Public Class Progress_
    Inherits Control
    Private _value As Double
    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
        SetStyle(ControlStyles.Selectable, False)
        TabStop = False
        BackColor = Color.Transparent
        Height = Px(8)
        AccessibleRole = AccessibleRole.ProgressBar
    End Sub
    ''' <summary>0 to 1.</summary>
    Public Property Value As Double
        Get
            Return _value
        End Get
        Set(value As Double)
            _value = Math.Clamp(value, 0, 1)
            Invalidate()
        End Set
    End Property
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        FillRound(e.Graphics, New RectangleF(0, 0, Width - 1, Height - 1), (Height - 1) / 2.0F, Theme.Line)
        If _value > 0 Then FillRound(e.Graphics, New RectangleF(0, 0, Math.Max(Height, CSng((Width - 1) * _value)), Height - 1), (Height - 1) / 2.0F, Theme.Accent)
    End Sub
End Class

Public Module Menus
    Private Class Colors
        Inherits ProfessionalColorTable
        Public Overrides ReadOnly Property ToolStripDropDownBackground As Color = Theme.Surface
        Public Overrides ReadOnly Property ImageMarginGradientBegin As Color = Theme.Surface
        Public Overrides ReadOnly Property ImageMarginGradientMiddle As Color = Theme.Surface
        Public Overrides ReadOnly Property ImageMarginGradientEnd As Color = Theme.Surface
        Public Overrides ReadOnly Property MenuItemSelected As Color = Theme.AccentSoft
        Public Overrides ReadOnly Property MenuItemSelectedGradientBegin As Color = Theme.AccentSoft
        Public Overrides ReadOnly Property MenuItemSelectedGradientEnd As Color = Theme.AccentSoft
        Public Overrides ReadOnly Property MenuItemBorder As Color = Theme.AccentSoft
        Public Overrides ReadOnly Property MenuBorder As Color = Theme.Edge
        Public Overrides ReadOnly Property SeparatorDark As Color = Theme.Line
        Public Overrides ReadOnly Property SeparatorLight As Color = Theme.Surface
        Public Overrides ReadOnly Property CheckBackground As Color = Theme.AccentSoft
        Public Overrides ReadOnly Property CheckSelectedBackground As Color = Theme.AccentSoft
        Public Overrides ReadOnly Property ButtonSelectedBorder As Color = Theme.Accent
    End Class
    Private Class Renderer
        Inherits ToolStripProfessionalRenderer
        Public Sub New()
            MyBase.New(New Colors())
        End Sub
        Protected Overrides Sub OnRenderItemCheck(e As ToolStripItemImageRenderEventArgs)
            Glyph(e.Graphics, "check", New RectangleF(e.ImageRectangle.X, e.ImageRectangle.Y, Px(16), Px(16)), Theme.Accent)
        End Sub
    End Class
    Public Function Make() As ContextMenuStrip
        Return New ContextMenuStrip With {.Renderer = New Renderer(), .Font = Theme.Body, .ForeColor = Theme.Fore, .BackColor = Theme.Surface}
    End Function
    Public Function Add(m As ContextMenuStrip, text As String, action As Action) As ToolStripMenuItem
        Dim i As New ToolStripMenuItem(text.Replace("&", "&&")) With {.ForeColor = Theme.Fore, .Padding = New Padding(0, Px(3), 0, Px(3))}
        AddHandler i.Click, Sub() action()
        m.Items.Add(i)
        Return i
    End Function
End Module

''' <summary>One screen of the app: a title and its cards, scrolling when they do not fit.</summary>
Public Class Page
    Inherits Panel
    Public ReadOnly Property Content As New Stack With {.Gap = Px(14)}
    Public Sub New(title As String, subtitle As String)
        DoubleBuffered = True
        AutoScroll = True
        Dock = DockStyle.Fill
        BackColor = Theme.Back
        Theme.ScrollBars(Me)
        Content.AddAll(New Stack(New TextLine(title, Theme.Title), New TextLine(subtitle, Nothing, True)) With {.Gap = Px(2)})
        Controls.Add(Content)
    End Sub
    ''' <summary>True while a job runs here: the app then asks before it closes.</summary>
    Public Overridable ReadOnly Property IsBusy As Boolean = False
    Public Overridable Sub Entered()
    End Sub
    Public Sub Arrange()
        Dim margin_ = Px(32), w = Math.Min(Px(860), ClientSize.Width - margin_ * 2)
        If w < 50 Then Return
        Dim h = Content.HeightFor(w)
        If h + margin_ * 2 > ClientSize.Height AndAlso Not VerticalScroll.Visible Then
            w = Math.Min(Px(860), ClientSize.Width - SystemInformation.VerticalScrollBarWidth - margin_ * 2)
            h = Content.HeightFor(w)
        End If
        Content.SetBounds(margin_ + AutoScrollPosition.X, Px(26) + AutoScrollPosition.Y, w, h)
        AutoScrollMinSize = New Size(0, h + Px(26) + margin_)
        ' while the window gets smaller the old, wider content can leave a sideways scroll bar behind
        If HorizontalScroll.Visible AndAlso IsHandleCreated AndAlso Not _again Then
            _again = True
            BeginInvoke(Sub()
                            AutoScroll = False
                            AutoScroll = True
                            Arrange()
                            _again = False
                        End Sub)
        End If
    End Sub
    Private _again As Boolean
    Protected Overrides Sub OnClientSizeChanged(e As EventArgs)
        MyBase.OnClientSizeChanged(e)
        Arrange()
    End Sub
    ''' <summary>Scrolls just enough to see a card of this page completely (its top, when it is taller than the window).</summary>
    Public Sub ShowOnScreen(c As Control)
        Arrange()
        Dim top_ = Content.Top - AutoScrollPosition.Y + c.Top, bottom_ = top_ + c.Height + Px(26), now = -AutoScrollPosition.Y
        If bottom_ > now + ClientSize.Height Then now = bottom_ - ClientSize.Height
        If top_ - Px(12) < now Then now = Math.Max(0, top_ - Px(12))
        AutoScrollPosition = New Point(0, now)
    End Sub
    Protected Overrides Function ScrollToControl(activeControl As Control) As Point
        ' keep the place when a click gives focus to a large card
        Return If(TypeOf activeControl Is Stack, DisplayRectangle.Location, MyBase.ScrollToControl(activeControl))
    End Function
End Class

Public Module LayoutHelp
    ''' <summary>Something changed size: lay out the page or window it is on again.</summary>
    Public Sub Relayout(c As Control)
        Dim up = c
        While up IsNot Nothing
            If TypeOf up Is Stack OrElse TypeOf up Is Row Then up.PerformLayout()
            Dim p = TryCast(up, Page)
            If p IsNot Nothing Then
                p.Arrange()
                Return
            End If
            Dim d = TryCast(up, DialogBase)
            If d IsNot Nothing Then
                d.Arrange()
                Return
            End If
            up = up.Parent
        End While
    End Sub

    Public Function Labeled(caption As String, input As Control) As Stack
        Return New Stack(New TextLine(caption, Theme.Bold), input) With {.Gap = Px(5)}
    End Function
End Module
