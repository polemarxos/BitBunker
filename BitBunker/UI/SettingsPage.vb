Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class SettingsPage
    Inherits Page

    ''' <summary>The language or the colours changed: the window builds itself again.</summary>
    Public Event LookChanged()
    ''' <summary>The new version is downloaded and checked; the window locks everything and restarts.</summary>
    Public Event UpdateReady(folder As String)
    Private _updating As Boolean
    Private _updateCard As Card

    ''' <summary>From the update notice under the menu.</summary>
    Public Sub ShowUpdates()
        If _updateCard Is Nothing Then Return
        AutoScrollPosition = Point.Empty
        ShowOnScreen(_updateCard)
    End Sub

    Public Overrides ReadOnly Property IsBusy As Boolean
        Get
            Return _updating
        End Get
    End Property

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
        Dim portable_ As New Tick(Tr("Portable: keep the settings next to the app"), AppSettings.IsPortable)
        Dim startNote As New TextLine(Tr("Not available in portable mode, because it would leave an entry on this PC."), Theme.Small, True)
        Dim startCard As New Card(New TextLine(Tr("Start"), Theme.Section), start_,
                                  New TextLine(Tr("The vaults stay locked until you type the password. With this on, closing the window leaves BitBunker next to the clock; to end it, right-click its icon and choose Exit."), Theme.Small, True), startNote)
        Dim showPortable = Sub()
                               start_.Enabled = Not AppSettings.IsPortable
                               startCard.Show_(startNote, AppSettings.IsPortable)
                               Arrange()
                           End Sub
        AddHandler portable_.Changed, Sub()
                                          Try
                                              If portable_.Checked AndAlso Startup.IsOn() Then Startup.Turn(False)
                                              AppSettings.SetPortable(portable_.Checked)
                                              start_.Checked = Startup.IsOn()
                                              Log.Write(If(portable_.Checked, "Portable mode on", "Portable mode off"))
                                          Catch ex As Exception
                                              Log.Write("Could not change the portable mode", ex)
                                              portable_.Checked = AppSettings.IsPortable
                                              AskDialog.Tell(FindForm(), Tr("Something went wrong"), Tr("BitBunker cannot write to its own folder. Copy BitBunker.exe and winfsp-msil.dll to a USB disk or another folder first.") & vbLf & ex.Message)
                                          End Try
                                          showPortable()
                                      End Sub
        Dim portableCard As New Card(New TextLine(Tr("Portable"), Theme.Section), portable_,
                                     New TextLine(Tr("For a USB disk: settings and the log stay in the ""data"" folder next to BitBunker.exe, so nothing is kept on the PC. Copy the whole folder of the app. On another PC, a drive letter needs the free driver there too; without it, vaults open here in the app."), Theme.Small, True))

        ' updates
        Dim status As New TextLine("", Theme.Bold), notes As New TextLine("", Theme.Small, True)
        Dim check_ As New FlatButton(Tr("Check now")), update_ As New FlatButton(Tr("Update now"), Look.Primary), page_ As New FlatButton(Tr("What is new"))
        Dim auto_ As New Tick(Tr("Look for a new version when BitBunker starts"), s.CheckUpdates)
        Dim buttons As New Row(Nothing, check_, update_, page_)
        Dim updateCard As New Card(New TextLine(Tr("Updates"), Theme.Section), status, notes, Stack.Spaced(buttons, 4), auto_)
        Dim showUpdate = Sub(text_ As String, color_ As Color)
                             Dim info = Updater.Available
                             status.Say(If(text_ <> "", text_, If(info Is Nothing, Tr("Version {0}", Updater.CurrentVersion().ToString()), Tr("Version {0} is available.", info.Version.ToString()))), color_)
                             notes.Say(If(info Is Nothing, "", info.Notes))
                             updateCard.Show_(notes, info IsNot Nothing AndAlso info.Notes <> "")
                             update_.Visible = info IsNot Nothing
                             page_.Visible = info IsNot Nothing
                             buttons.PerformLayout()
                             Arrange()
                         End Sub
        AddHandler auto_.Changed, Sub()
                                      s.CheckUpdates = auto_.Checked
                                      s.Save()
                                  End Sub
        AddHandler page_.Click, Sub() Shell.OpenLink(Updater.Available?.PageUrl)
        AddHandler check_.Click, Async Sub()
                                     check_.Enabled = False
                                     showUpdate(Tr("Looking..."), Color.Empty)
                                     Try
                                         Dim info = Await Updater.GetLatestAsync()
                                         Updater.Available = If(UpdateLogic.IsNewer(info.Version, Updater.CurrentVersion()), info, Nothing)
                                         showUpdate(If(Updater.Available Is Nothing, Tr("You have the newest version, {0}.", Updater.CurrentVersion().ToString()), ""), If(Updater.Available Is Nothing, Theme.Good, Theme.Accent))
                                     Catch ex As Exception
                                         Log.Write("Update check failed", ex)
                                         showUpdate(Tr("GitHub could not be reached. Try again later."), Theme.Warn)
                                     End Try
                                     If Not IsDisposed Then check_.Enabled = True
                                 End Sub
        AddHandler update_.Click, Async Sub()
                                      Dim info = Updater.Available
                                      If info Is Nothing Then Return
                                      update_.Enabled = False : check_.Enabled = False
                                      _updating = True
                                      Try
                                          Dim progress As New Progress(Of Integer)(Sub(p) status.Say(If(p >= 100, Tr("Checking the download..."), Tr("Downloading... {0}%", p)), Theme.Accent))
                                          status.Say(Tr("Downloading... {0}%", 0), Theme.Accent)
                                          ' all of it away from the window, which stays usable: downloading, checking and unpacking take a while
                                          Dim folder = Await Task.Run(Function() Updater.DownloadAsync(info, progress))
                                          status.Say(Tr("Ready. BitBunker closes and starts again."), Theme.Good)
                                          _updating = False
                                          RaiseEvent UpdateReady(folder)
                                      Catch ex As Exception
                                          Log.Write("Update failed", ex)
                                          showUpdate(Tr("The update did not work: {0}", ex.Message), Theme.Danger)
                                      Finally
                                          _updating = False
                                          If Not IsDisposed Then update_.Enabled = True : check_.Enabled = True
                                      End Try
                                  End Sub
        update_.Visible = False
        page_.Visible = False
        ' a waiting update comes first, so it is seen at once
        If Updater.Available IsNot Nothing Then
            updateCard.Tint = Theme.Gold
            Content.Controls.Add(updateCard)
            Content.Controls.SetChildIndex(updateCard, 1)      ' right under the title
            Content.AddAll(keyCard, startCard, portableCard)
        Else
            Content.AddAll(keyCard, startCard, portableCard, updateCard)
        End If
        _updateCard = updateCard
        showPortable()
        showUpdate("", If(Updater.Available Is Nothing, Color.Empty, Theme.Accent))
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
