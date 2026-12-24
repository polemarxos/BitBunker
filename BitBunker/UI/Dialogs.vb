Imports System.Drawing
Imports System.Windows.Forms

''' <summary>A small window that is exactly as tall as its content.</summary>
Public Class DialogBase
    Inherits Form
    Protected ReadOnly Property Content As New Stack With {.Gap = Px(12)}
    Protected ReadOnly Property Message As New TextLine("")
    Private ReadOnly _width As Integer

    Public Sub New(title As String, width_ As Integer)
        Text = "BitBunker"
        AutoScaleMode = AutoScaleMode.None
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False
        MinimizeBox = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        BackColor = Theme.Surface
        Font = Theme.Body
        Icon = Theme.AppIcon(32)
        _width = Px(width_)
        Content.AddAll(New TextLine(title, Theme.Section))
        Controls.Add(Content)
    End Sub

    Protected Sub Finish(main As FlatButton, cancel As FlatButton)
        Content.AddAll(Message)
        Content.Show_(Message, False)
        Dim buttons As New Row(Nothing) With {.ToRight = True, .Height = Px(38)}
        If cancel IsNot Nothing Then
            cancel.DialogResult = DialogResult.Cancel
            AddHandler cancel.Click, Sub()
                                         DialogResult = DialogResult.Cancel
                                         Close()
                                     End Sub
            buttons.Controls.Add(cancel)
            CancelButton = cancel
        End If
        buttons.Controls.Add(main)
        Content.AddAll(Stack.Spaced(buttons, 8))
        Arrange()
    End Sub

    Protected Sub Problem(text_ As String)
        Content.Show_(Message, text_ <> "")
        Message.Say(text_, Theme.Danger)
    End Sub

    Public Sub Arrange()
        Dim pad = Px(24), h = Content.HeightFor(_width - pad * 2)
        ClientSize = New Size(_width, h + pad * 2)
        Content.SetBounds(pad, pad, _width - pad * 2, h)
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me)
    End Sub
End Class

Public Class AskDialog
    Inherits DialogBase
    Private ReadOnly _main As FlatButton
    Public Sub New(title As String, text_ As String, main As String, Optional cancel As String = "", Optional danger As Boolean = False)
        MyBase.New(title, 480)
        Content.AddAll(New TextLine(text_))
        _main = New FlatButton(main, If(danger, Look.Danger, Look.Primary))
        AddHandler _main.Click, Sub()
                                    DialogResult = DialogResult.OK
                                    Close()
                                End Sub
        Dim no = If(cancel = "", Nothing, New FlatButton(cancel))
        Finish(_main, no)
        If no Is Nothing Then CancelButton = _main
        ' a dangerous question starts on the safe answer
        AddHandler Shown, Sub() ActiveControl = If(danger AndAlso no IsNot Nothing, no, _main)
    End Sub

    ''' <summary>The self-test answers questions by itself.</summary>
    Public Shared Property AutoAnswer As Func(Of String, Boolean)

    Public Shared Function Ask(owner As IWin32Window, title As String, text_ As String, main As String, cancel As String, Optional danger As Boolean = False) As Boolean
        If AutoAnswer IsNot Nothing Then Return AutoAnswer.Invoke(title & ": " & text_)
        Using d As New AskDialog(title, text_, main, cancel, danger)
            Return d.ShowDialog(owner) = DialogResult.OK
        End Using
    End Function

    Public Shared Sub Tell(owner As IWin32Window, title As String, text_ As String)
        If AutoAnswer IsNot Nothing Then
            AutoAnswer.Invoke(title & ": " & text_)
            Return
        End If
        Using d As New AskDialog(title, text_, Tr("OK"))
            d.ShowDialog(owner)
        End Using
    End Sub
End Class

''' <summary>Asks for a vault's password; stays open while it is being checked.</summary>
Public Class PasswordDialog
    Inherits DialogBase
    Private ReadOnly _field As New Field(Tr("Password"), True)
    Private ReadOnly _ok As FlatButton
    Private ReadOnly _no As New FlatButton(Tr("Cancel"))
    Private _working As Boolean

    ''' <summary>open does the work in the background and throws when it fails.</summary>
    Public Sub New(title As String, text_ As String, button As String, open As Action(Of String))
        MyBase.New(title, 440)
        _ok = New FlatButton(button, Look.Primary)
        Content.AddAll(New TextLine(text_, Theme.Small, True), Labeled(Tr("Password"), _field))
        Finish(_ok, _no)
        Dim go = Async Sub()
                     If _working Then Return
                     If _field.Value = "" Then
                         Problem(Tr("Type a password."))
                         _field.Box.Focus()
                         Return
                     End If
                     _working = True
                     _ok.Enabled = False : _no.Enabled = False : _field.Enabled = False
                     Problem("")
                     Dim old = _ok.Text
                     _ok.Text = Tr("One moment...")
                     Dim pw = _field.Value
                     Try
                         Await Threading.Tasks.Task.Run(Sub() open(pw))
                         _working = False
                         DialogResult = DialogResult.OK
                         Close()
                     Catch ex As Exception
                         _working = False
                         Log.Write("Could not open a vault", ex)
                         _ok.Text = old
                         _ok.Enabled = True : _no.Enabled = True : _field.Enabled = True
                         Problem(ex.Message)
                         _field.Box.Focus()
                         _field.Box.SelectAll()
                     End Try
                 End Sub
        AddHandler _ok.Click, Sub() go()
        AddHandler _field.Accepted, Sub() go()
        AddHandler FormClosing, Sub(s, e) If _working Then e.Cancel = True
        AddHandler Shown, Sub() _field.Box.Focus()
        AddHandler FormClosed, Sub() _field.Wipe()
    End Sub
End Class

''' <summary>A new password twice, for a new vault or a change.</summary>
Public Class NewPasswordDialog
    Inherits DialogBase
    Private ReadOnly _old As Field
    Private ReadOnly _a As New Field(Tr("New password"), True)
    Private ReadOnly _b As New Field(Tr("Again"), True)
    Private _working As Boolean

    Public Sub New(title As String, text_ As String, button As String, askOld As Boolean, work As Action(Of String, String), Optional oldLabel As String = "", Optional newLabel As String = "")
        MyBase.New(title, 460)
        Dim ok As New FlatButton(button, Look.Primary), no As New FlatButton(Tr("Cancel")), bar As New StrengthBar()
        Content.AddAll(New TextLine(text_, Theme.Small, True))
        If askOld Then
            _old = New Field(Tr("Current password"), True)
            Content.AddAll(Labeled(If(oldLabel = "", Tr("Current password"), oldLabel), _old))
        End If
        Content.AddAll(Labeled(If(newLabel = "", Tr("New password"), newLabel), _a), bar, Labeled(Tr("Again"), _b),
                       New TextLine(Tr("If you forget the password, nobody can open the files again."), Theme.Small, True))
        AddHandler _a.Box.TextChanged, Sub() bar.Rate(_a.Value)
        Finish(ok, no)
        Dim go = Async Sub()
                     If _working Then Return
                     Dim problem_ = CheckNew(_a.Value, _b.Value)
                     If askOld AndAlso _old.Value = "" Then problem_ = Tr("Type the current password.")
                     If problem_ <> "" Then
                         Problem(problem_)
                         Return
                     End If
                     _working = True
                     ok.Enabled = False : no.Enabled = False
                     Problem("")
                     Dim oldPw = If(askOld, _old.Value, ""), newPw = _a.Value
                     Try
                         Await Threading.Tasks.Task.Run(Sub() work(oldPw, newPw))
                         _working = False
                         DialogResult = DialogResult.OK
                         Close()
                     Catch ex As Exception
                         _working = False
                         Log.Write("Password dialog", ex)
                         ok.Enabled = True : no.Enabled = True
                         Problem(ex.Message)
                     End Try
                 End Sub
        AddHandler ok.Click, Sub() go()
        AddHandler _b.Accepted, Sub() go()
        AddHandler _a.Accepted, Sub() _b.Box.Focus()
        AddHandler FormClosing, Sub(s, e) If _working Then e.Cancel = True
        AddHandler Shown, Sub() ActiveControl = If(_old, _a).Box
        AddHandler FormClosed, Sub()
                                   _old?.Wipe() : _a.Wipe() : _b.Wipe()
                               End Sub
    End Sub

    ''' <summary>"" when the two passwords are fine.</summary>
    Public Shared Function CheckNew(a As String, b As String) As String
        If a.Length < Passwords.MinimumLength Then Return Tr("The password needs at least {0} characters.", Passwords.MinimumLength)
        If a <> b Then Return Tr("The two passwords are not the same.")
        Return ""
    End Function
End Class
