Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Windows.Forms

Public Class SettingsPage
    Inherits Page

    ''' <summary>The language or the colours changed: the window builds itself again.</summary>
    Public Event LookChanged()

    Public Sub New()
        MyBase.New(Tr("Settings"), Tr("Passwords are never saved anywhere."))
        Dim s = AppSettings.Current
        Dim lang_ As New Choices(If(s.Language = "el", 1, If(s.Language = "en", 2, 0)), Tr("Like Windows"), "Ελληνικά", "English")
        AddHandler lang_.Changed, Sub(i)
                                      s.Language = {"", "el", "en"}(i)
                                      s.Save()
                                      RaiseEvent LookChanged()
                                  End Sub
        Dim theme_ As New Choices(s.Theme, Tr("Like Windows"), Tr("Light"), Tr("Dark"))
        AddHandler theme_.Changed, Sub(i)
                                       s.Theme = i
                                       s.Save()
                                       RaiseEvent LookChanged()
                                   End Sub
        Content.AddAll(New Card(New TextLine(Tr("Look"), Theme.Section), Labeled(Tr("Language"), lang_), Labeled(Tr("Colours"), theme_)))

        Dim idle As New Picker(Function() IdleChoices(), s.IdleMinutes.ToString(), 240) With {.AccessibleName = Tr("Lock vaults that are not used")}
        AddHandler idle.Changed, Sub()
                                     s.IdleMinutes = Integer.Parse(idle.Value)
                                     s.Save()
                                 End Sub
        Dim sleep As New Tick(Tr("Lock when the PC goes to sleep"), s.LockOnSleep), winLock As New Tick(Tr("Lock when Windows is locked (Win+L)"), s.LockOnWinLock)
        AddHandler sleep.Changed, Sub()
                                      s.LockOnSleep = sleep.Checked
                                      s.Save()
                                  End Sub
        AddHandler winLock.Changed, Sub()
                                        s.LockOnWinLock = winLock.Checked
                                        s.Save()
                                    End Sub
        Content.AddAll(New Card(New TextLine(Tr("Automatic locking"), Theme.Section), Labeled(Tr("Lock vaults that are not used"), New Row(Nothing, idle)), sleep, winLock,
                                New TextLine(Tr("A vault with files open in another program stays open, so you do not lose unsaved work."), Theme.Small, True)))

        Dim key As New Picker(Function() LockKey.Choices(), s.LockKey, 240) With {.AccessibleName = Tr("Keys that lock everything")}, taken As New TextLine("", Theme.Small)
        Dim keyCard As New Card(New TextLine(Tr("Lock everything at once"), Theme.Section), Labeled(Tr("Keys that lock everything"), New Row(Nothing, key)), taken,
                                New TextLine(Tr("They work from any program and also close vaults with open files, so changes that are not saved there are lost."), Theme.Small, True))
        Dim showTaken = Sub()
                            taken.Say(If(LockKey.Works, "", Tr("Another program already uses these keys. Choose others.")), Theme.Danger)
                            keyCard.Show_(taken, Not LockKey.Works)
                            Arrange()
                        End Sub
        AddHandler key.Changed, Sub()
                                    s.LockKey = key.Value
                                    s.Save()
                                    LockKey.Apply()
                                    showTaken()
                                End Sub
        Dim start_ As New Tick(Tr("Start with Windows, next to the clock"), Startup.IsOn())
        AddHandler start_.Changed, Sub()
                                       Try
                                           Startup.Turn(start_.Checked)
                                       Catch ex As Exception
                                           Log.Write("Could not change the startup entry", ex)
                                           AskDialog.Tell(FindForm(), Tr("Something went wrong"), ex.Message)
                                       End Try
                                   End Sub
        Content.AddAll(keyCard, New Card(New TextLine(Tr("Start"), Theme.Section), start_,
                                         New TextLine(Tr("The vaults stay locked until you type the password. With this on, closing the window leaves BitBunker next to the clock; to end it, right-click its icon and choose Exit."), Theme.Small, True)))
        keyCard.Show_(taken, False)
        If Not LockKey.Works Then showTaken()

        Dim log_ As New FlatButton(Tr("Copy the log")), tools_ As New FlatButton(Tr("Open the tools folder"), Look.Normal, "folder"), site As New FlatButton("WinFsp"), secTool As New FlatButton("sec-decryptor")
        AddHandler log_.Click, Sub()
                                   Try
                                       Clipboard.SetText(Log.ForReport())
                                       log_.Text = Tr("Copied") : log_.Invalidate()
                                   Catch ex As Runtime.InteropServices.ExternalException
                                   End Try
                               End Sub
        AddHandler tools_.Click, Sub()
                                     Try
                                         Directory.CreateDirectory(DriveSupport.ToolsFolder())
                                         Shell.OpenFolder(DriveSupport.ToolsFolder())
                                     Catch ex As Exception
                                         Log.Write("Could not open the tools folder", ex)
                                     End Try
                                 End Sub
        AddHandler secTool.Click, Sub() Shell.OpenLink("https://github.com/OK111/sec-decryptor")
        AddHandler site.Click, Sub() Shell.OpenLink("https://github.com/winfsp/winfsp")
        Content.AddAll(New Card(New TextLine("BitBunker " & GetType(SettingsPage).Assembly.GetName().Version.ToString(3), Theme.Section),
                                New TextLine(Tr("Encryption: AES-256-GCM. The key comes from your password with PBKDF2-SHA256, {0} rounds.", Fmt.Number(Passwords.Iterations)), Nothing, True),
                                New TextLine(Tr("Drives use {0}.", "WinFsp - Windows File System Proxy, Copyright (C) Bill Zissimopoulos"), Theme.Small, True),
                                New TextLine(Tr("Sound and video use {0}.", "ffmpeg (ffmpeg.org, GPL)"), Theme.Small, True),
                                New TextLine(Tr("Opening .sec folders is based on what the open source tool {0} found out about them.", "sec-decryptor (OK111, MIT)"), Theme.Small, True),
                                Stack.Spaced(New Row(Nothing, log_, tools_, site, secTool), 4)))
        Arrange()
    End Sub

    Private Shared Function IdleChoices() As List(Of KeyValuePair(Of String, String))
        Return {0, 5, 15, 30, 60, 120}.Select(Function(m) KeyValuePair.Create(m.ToString(), If(m = 0, Tr("Never"), If(m < 60, Tr("After {0} minutes", m), If(m = 60, Tr("After 1 hour"), Tr("After {0} hours", m \ 60)))))).ToList()
    End Function
End Class
