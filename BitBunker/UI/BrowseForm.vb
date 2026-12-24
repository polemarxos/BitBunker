Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Looks inside an open vault without any driver: copy files in and out, folders, rename, delete.</summary>
Public Class BrowseForm
    Inherits Form

    Private ReadOnly _store As FileStore
    Private _folder As VaultNode
    Private ReadOnly _list As New SmoothList()
    Private ReadOnly _path As New TextLine("", Theme.Bold) With {.OneLine = True}
    Private ReadOnly _status As New TextLine("", Theme.Small, True) With {.OneLine = True}
    Private ReadOnly _up As New FlatButton("", Look.Normal, "up") With {.AccessibleName = Tr("Up one folder")}
    Private ReadOnly _addFiles As New FlatButton(Tr("Add files"), Look.Primary, "in")
    Private ReadOnly _addFolder As New FlatButton(Tr("Add folder"), Look.Normal, "in")
    Private ReadOnly _out As New FlatButton(Tr("Copy out"), Look.Normal, "out")
    Private ReadOnly _new As New FlatButton(Tr("New folder"), Look.Normal, "plus")
    Private ReadOnly _del As New FlatButton(Tr("Delete"), Look.Normal, "trash")
    Private ReadOnly _cancel As New FlatButton(Tr("Cancel"))
    Private ReadOnly _bar As New Progress_()
    Private ReadOnly _tools As Row, _where As Row, _foot As Row
    Private _source As CancellationTokenSource
    Private _force As Boolean
    Private _work As Task
    ''' <summary>The other folder a running copy reads from, or "".</summary>
    Public Property CopiesFrom As String = ""
    Private _sort As Integer = 0
    Private _descending As Boolean

    Private Class SmoothList
        Inherits ListView
        Public Sub New()
            DoubleBuffered = True
            SetStyle(ControlStyles.OptimizedDoubleBuffer Or ControlStyles.AllPaintingInWmPaint, True)
        End Sub
    End Class

    Public Sub New(store As FileStore)
        _store = store
        _folder = store.Root
        Text = Path.GetFileName(store.Folder) & " – BitBunker"
        AutoScaleMode = AutoScaleMode.None
        Icon = Theme.AppIcon(32)
        Font = Theme.Body
        BackColor = Theme.Back
        StartPosition = FormStartPosition.CenterScreen
        _tools = New Row(Nothing, _addFiles, _addFolder, _out, _new, _del)
        _where = New Row(_path, _up, _path)
        _foot = New Row(_status, _status, _cancel)
        ClientSize = New Size(Math.Max(Px(860), _tools.Controls.Cast(Of Control)().Sum(Function(c) c.Width) + Px(8) * 4 + Px(40)), Px(560))
        MinimumSize = New Size(ClientSize.Width - Px(60), Px(380))
        MinimumSize = New Size(Math.Min(Width, MinimumSize.Width + Px(60)), MinimumSize.Height)

        _list.View = View.Details
        _list.FullRowSelect = True
        _list.HideSelection = False
        _list.LabelEdit = Not store.IsReadOnly
        _list.AllowDrop = Not store.IsReadOnly
        _list.BorderStyle = BorderStyle.None
        _list.BackColor = Theme.Surface
        _list.ForeColor = Theme.Fore
        _list.OwnerDraw = True
        _list.AccessibleName = Tr("Files in the vault")
        _list.Columns.Add(Tr("Name"), Px(440))
        _list.Columns.Add(Tr("Size"), Px(120), HorizontalAlignment.Right)
        _list.Columns.Add(Tr("Changed"), Px(190))
        _list.SmallImageList = New ImageList With {.ImageSize = New Size(Px(20), Px(26)), .ColorDepth = ColorDepth.Depth32Bit}
        For Each name_ In {"folder", "file"}
            Dim b As New Bitmap(Px(20), Px(26))
            Using g = Graphics.FromImage(b)
                Glyph(g, name_, New RectangleF(0, (Px(26) - Px(20)) / 2.0F, Px(20), Px(20)), If(name_ = "folder", Theme.Accent, Theme.Muted))
            End Using
            _list.SmallImageList.Images.Add(name_, b)
        Next
        Theme.ScrollBars(_list)
        AddHandler _list.DrawColumnHeader, AddressOf DrawHeader
        AddHandler _list.DrawItem, Sub(s, e) e.DrawDefault = False
        AddHandler _list.DrawSubItem, AddressOf DrawCell
        AddHandler _list.ItemActivate, Sub() OpenSelected()
        AddHandler _list.SelectedIndexChanged, Sub() RefreshButtons()
        AddHandler _list.AfterLabelEdit, AddressOf RenameItem
        AddHandler _list.ColumnClick, Sub(s, e)
                                          If _sort = e.Column Then _descending = Not _descending Else _descending = False
                                          _sort = e.Column
                                          Reload()
                                      End Sub
        AddHandler _list.DragEnter, Sub(s, e) If e.Data.GetDataPresent(DataFormats.FileDrop) AndAlso Not IsBusy Then e.Effect = DragDropEffects.Copy
        AddHandler _list.DragDrop, Sub(s, e)
                                       Dim files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
                                       If files IsNot Nothing Then BringIn(files)
                                   End Sub
        AddHandler _list.KeyDown, Sub(s, e)
                                      Select Case e.KeyCode
                                          Case Keys.Back : GoUp()
                                          Case Keys.Delete : DeleteSelected()
                                          Case Keys.F2 : If _list.SelectedItems.Count = 1 AndAlso _list.LabelEdit Then _list.SelectedItems(0).BeginEdit()
                                          Case Keys.F5 : Reload()
                                          Case Keys.A
                                              If e.Control Then
                                                  For Each i As ListViewItem In _list.Items
                                                      i.Selected = True
                                                  Next
                                              End If
                                      End Select
                                  End Sub
        AddHandler _list.ClientSizeChanged, Sub() FitColumns()
        Controls.AddRange({_tools, _where, _list, _bar, _foot})
        AddHandler _up.Click, Sub() GoUp()
        AddHandler _addFiles.Click, Sub()
                                        Using d As New OpenFileDialog With {.Multiselect = True, .Title = Tr("Choose files to add")}
                                            If d.ShowDialog(Me) = DialogResult.OK Then BringIn(d.FileNames)
                                        End Using
                                    End Sub
        AddHandler _addFolder.Click, Sub()
                                         Dim p = Shell.PickFolder(Me, Tr("Choose a folder to add"))
                                         If p <> "" Then BringIn({p})
                                     End Sub
        AddHandler _out.Click, Sub()
                                   Dim p = Shell.PickFolder(Me, Tr("Copy to which folder?"))
                                   If p <> "" Then CopyOut(p)
                               End Sub
        AddHandler _new.Click, Sub() NewFolder()
        AddHandler _del.Click, Sub() DeleteSelected()
        AddHandler _cancel.Click, Sub()
                                      _cancel.Enabled = False
                                      _source?.Cancel()
                                  End Sub
        AddHandler Activated, Sub() If Not IsBusy Then Reload()
        _bar.Visible = False
        _cancel.Visible = False
        Reload()
    End Sub

    Public ReadOnly Property IsBusy As Boolean
        Get
            Return _source IsNot Nothing
        End Get
    End Property

    ''' <summary>The vault is being locked.</summary>
    Public Sub CloseNow()
        _force = True
        _source?.Cancel()
        ' the copy stops at its next piece and removes the half file, while the vault is still open
        Try
            _work?.Wait(5000)
        Catch ex As AggregateException
        End Try
        Close()
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If IsBusy AndAlso Not _force AndAlso e.CloseReason = CloseReason.UserClosing Then
            e.Cancel = True
            AskDialog.Tell(Me, Tr("Files are still being copied"), Tr("Wait for the copy to finish, or cancel it first."))
        End If
        MyBase.OnFormClosing(e)
    End Sub

    Protected Overrides Sub OnHandleCreated(e As EventArgs)
        MyBase.OnHandleCreated(e)
        Theme.TitleBar(Me)
    End Sub

    Protected Overrides Sub OnLayout(e As LayoutEventArgs)
        MyBase.OnLayout(e)
        If _foot Is Nothing Then Return
        Dim pad = Px(20), w = ClientSize.Width - pad * 2, y = pad, h = Px(38)
        _tools.SetBounds(pad, y, w, h) : y += h + Px(12)
        _where.SetBounds(pad, y, w, h) : y += h + Px(12)
        Dim bottom_ = ClientSize.Height - Px(12) - h
        _foot.SetBounds(pad, bottom_, w, h)
        _bar.SetBounds(pad, bottom_ - Px(12), w, Px(6))
        _list.SetBounds(pad, y, w, Math.Max(Px(60), bottom_ - y - Px(18)))
        FitColumns()
    End Sub

    Private Sub FitColumns()
        If _list.Columns.Count < 3 Then Return
        Dim w = Math.Max(Px(160), _list.ClientSize.Width - _list.Columns(1).Width - _list.Columns(2).Width)
        If _list.Columns(0).Width <> w Then _list.Columns(0).Width = w
    End Sub

    Private Sub DrawHeader(sender As Object, e As DrawListViewColumnHeaderEventArgs)
        Using b As New SolidBrush(Theme.Hover), p As New Pen(Theme.Line)
            e.Graphics.FillRectangle(b, e.Bounds)
            e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1)
        End Using
        Dim text_ = e.Header.Text & If(_sort = e.ColumnIndex, If(_descending, "  ↓", "  ↑"), "")
        TextRenderer.DrawText(e.Graphics, text_, Theme.Small, Rectangle.Inflate(e.Bounds, -Px(8), 0), Theme.Muted,
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or If(e.Header.TextAlign = HorizontalAlignment.Right, TextFormatFlags.Right, TextFormatFlags.Left))
    End Sub

    Private Sub DrawCell(sender As Object, e As DrawListViewSubItemEventArgs)
        Using b As New SolidBrush(If(e.Item.Selected, Theme.AccentSoft, Theme.Surface))
            e.Graphics.FillRectangle(b, e.Bounds)
        End Using
        Dim r = Rectangle.Inflate(e.Bounds, -Px(8), 0)
        If e.ColumnIndex = 0 Then
            Dim image_ = _list.SmallImageList.Images(e.Item.ImageKey)
            e.Graphics.DrawImage(image_, e.Bounds.X + Px(8), e.Bounds.Y + (e.Bounds.Height - image_.Height) \ 2)
            r = New Rectangle(e.Bounds.X + Px(36), e.Bounds.Y, e.Bounds.Width - Px(40), e.Bounds.Height)
        End If
        TextRenderer.DrawText(e.Graphics, e.SubItem.Text, Theme.Body, r, If(e.ColumnIndex = 0, Theme.Fore, Theme.Muted),
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or If(e.ColumnIndex = 1, TextFormatFlags.Right, TextFormatFlags.Left))
    End Sub

    Private Sub Reload()
        ' the folder may have been deleted or moved through the drive
        While _folder.Deleted
            _folder = _folder.Parent
        End While
        Dim selected_ = _list.SelectedItems.Cast(Of ListViewItem)().Select(Function(i) i.Tag).ToHashSet()
        Dim items = _store.List(_folder).AsEnumerable()
        Select Case _sort
            Case 1 : items = items.OrderBy(Function(n) n.Size).ThenBy(Function(n) n.Name, StringComparer.CurrentCultureIgnoreCase)
            Case 2 : items = items.OrderBy(Function(n) n.Modified)
            Case Else : items = items.OrderBy(Function(n) n.Name, StringComparer.CurrentCultureIgnoreCase)
        End Select
        If _descending Then items = items.Reverse()
        items = items.OrderBy(Function(n) If(n.IsFolder, 0, 1)).ToArray()
        _list.BeginUpdate()
        _list.Items.Clear()
        _list.Items.AddRange(items.Select(Function(n) New ListViewItem({n.Name, If(n.IsFolder, "", Fmt.Bytes(n.Size)), DateTime.FromFileTimeUtc(Math.Max(0, n.Modified)).ToLocalTime().ToString("g")}, If(n.IsFolder, "folder", "file")) With {.Tag = n, .Selected = selected_.Contains(n)}).ToArray())
        _list.EndUpdate()
        _path.Say(Path.GetFileName(_store.Folder) & If(_folder.Parent Is Nothing, "", _folder.FullPath.Replace("\", "  ›  ")))
        _status.Say(If(_list.Items.Count = 0 AndAlso Not _store.IsReadOnly, Tr("This folder is empty. Drop files here to add them."), Tr("{0} items", _list.Items.Count)), Color.Empty)
        RefreshButtons()
    End Sub

    Private Sub RefreshButtons()
        Dim idle = Not IsBusy, writable = idle AndAlso Not _store.IsReadOnly
        _addFiles.Enabled = writable : _addFolder.Enabled = writable : _new.Enabled = writable
        _del.Enabled = writable AndAlso _list.SelectedItems.Count > 0
        _out.Enabled = idle AndAlso _list.SelectedItems.Count > 0
        _up.Enabled = idle AndAlso _folder.Parent IsNot Nothing
        _list.Enabled = idle
        _bar.Visible = Not idle
        If _cancel.Visible <> Not idle Then _cancel.Visible = Not idle
    End Sub

    Private Function Chosen() As VaultNode()
        Return _list.SelectedItems.Cast(Of ListViewItem)().Select(Function(i) DirectCast(i.Tag, VaultNode)).ToArray()
    End Function

    Private Sub OpenSelected()
        Dim n = Chosen().FirstOrDefault()
        If n Is Nothing Then Return
        If n.IsFolder Then
            _folder = n
            Reload()
        Else
            _status.Say(Tr("To open a file, copy it out first, or open the vault as a drive."), Theme.Warn)
        End If
    End Sub

    Private Sub GoUp()
        If _folder.Parent Is Nothing OrElse IsBusy Then Return
        _folder = _folder.Parent
        Reload()
    End Sub

    ''' <summary>Runs one copy job with progress; the vault stays usable from the drive meanwhile.</summary>
    Private Async Function Job(total As Func(Of Long), work As Action(Of IProgress(Of Long), CancellationToken), doneText As Func(Of String)) As Task
        If IsBusy Then Return
        _source = New CancellationTokenSource()
        Dim token = _source.Token, nextUpdate = 0L, size = 0L, message = "", color_ = Color.Empty
        _cancel.Enabled = True
        _bar.Value = 0
        _status.Say(Tr("Counting the files..."))
        RefreshButtons()
        Try
            size = Await Task.Run(total)
            Dim progress As New Progress(Of Long)(Sub(done)
                                                      If Not IsBusy OrElse Environment.TickCount64 < nextUpdate Then Return
                                                      nextUpdate = Environment.TickCount64 + 60
                                                      _bar.Value = If(size <= 0, 0, done / size)
                                                      _status.Say(Tr("{0} of {1}", Fmt.Bytes(Math.Min(done, size)), Fmt.Bytes(size)))
                                                  End Sub)
            _work = Task.Run(Sub() work(progress, token))
            Await _work
            message = doneText() : color_ = Theme.Good
        Catch ex As OperationCanceledException
            message = Tr("Cancelled. What was already copied stays.") : color_ = Theme.Warn
        Catch ex As Exception
            Log.Write("Copy failed", ex)
            message = Tr("The copy stopped: {0}", ex.Message) : color_ = Theme.Danger
        Finally
            _source.Dispose()
            _source = Nothing
            _work = Nothing
            CopiesFrom = ""
        End Try
        If IsDisposed OrElse _force Then Return
        Reload()
        _status.Say(message, color_)
    End Function

    Friend Async Function BringIn(files As String()) As Task
        Dim target = _folder, skipped As New List(Of String)
        Await Job(Function() files.Sum(Function(f) If(Directory.Exists(f), Scan(f).Bytes, New FileInfo(f).Length)),
                  Sub(p, t)
                      Dim before = 0L
                      For Each f In files
                          Dim last = before
                          DirectCast(_store, VaultStore).Import(f, target, New Relay(Sub(d)
                                                                 last = before + d
                                                                 p.Report(last)
                                                             End Sub), t, skipped)
                          before = last
                      Next
                  End Sub,
                  Function() Tr("Added. The originals are still where they were, unencrypted.") & If(skipped.Count > 0, " " & Tr("{0} links were left out.", skipped.Count), ""))
    End Function

    Friend Async Function BringFrom(other As FileStore) As Task
        If IsBusy Then Return
        Dim vault = DirectCast(_store, VaultStore), size = other.Totals().Bytes
        CopiesFrom = other.Folder
        Await Job(Function() size,
                  Sub(p, t)
                      JobCard.CheckSpace(vault.Folder, size)
                      Dim name_ = VaultsPage.TitleOf(other.Folder), free = name_, i = 2
                      While vault.Find("\" & free) IsNot Nothing
                          free = name_ & " (" & i & ")"
                          i += 1
                      End While
                      Dim target = vault.CreateNode("\" & free, True), before = 0L
                      For Each n In other.List(other.Root)
                          Dim last = before
                          vault.ImportFrom(other, n, target, New Relay(Sub(d)
                                                                           last = before + d
                                                                           p.Report(last)
                                                                       End Sub), t)
                          before = last
                      Next
                  End Sub,
                  Function() Tr("Copied into the vault. The .sec folder is still where it was."))
    End Function

    Friend Async Function CopyOut(folder As String) As Task
        Dim nodes = Chosen()
        If nodes.Length = 0 Then Return
        If IsInside(folder, _store.Folder) Then
            _status.Say(Tr("Choose a folder outside the vault."), Theme.Danger)
            Return
        End If
        Await Job(Function() nodes.Sum(Function(n) TreeSize(n)),
                  Sub(p, t)
                      Dim before = 0L
                      For Each n In nodes
                          Dim last = before
                          _store.Export(n, folder, New Relay(Sub(d)
                                                                 last = before + d
                                                                 p.Report(last)
                                                             End Sub), t)
                          before = last
                      Next
                  End Sub,
                  Function() Tr("Copied to {0}. The copies are not encrypted.", folder))
    End Function

    Private Function TreeSize(n As VaultNode) As Long
        Return If(n.IsFolder, _store.List(n).Sum(Function(c) TreeSize(c)), n.Size)
    End Function

    Private Class Relay
        Implements IProgress(Of Long)
        Private ReadOnly _action As Action(Of Long)
        Public Sub New(action As Action(Of Long))
            _action = action
        End Sub
        Public Sub Report(value As Long) Implements IProgress(Of Long).Report
            _action(value)
        End Sub
    End Class

    Friend Sub SelectAllForTest()
        For Each i As ListViewItem In _list.Items
            i.Selected = True
        Next
    End Sub

    Friend Sub NewFolder()
        Try
            Dim name_ = Tr("New folder"), i = 2, base_ = _folder.FullPath.TrimEnd("\"c) & "\"
            While _store.Find(base_ & name_) IsNot Nothing
                name_ = Tr("New folder") & " (" & i & ")"
                i += 1
            End While
            Dim n = _store.CreateNode(base_ & name_, True)
            Reload()
            Dim item = _list.Items.Cast(Of ListViewItem)().First(Function(x) x.Tag Is n)
            _list.SelectedItems.Clear()
            item.Selected = True
            item.EnsureVisible()
            _list.Focus()
            item.BeginEdit()
        Catch ex As Exception
            Log.Write("Could not make a folder", ex)
            _status.Say(ex.Message, Theme.Danger)
        End Try
    End Sub

    Private Shared ReadOnly BadNames As New System.Text.RegularExpressions.Regex("^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)

    Private Sub RenameItem(sender As Object, e As LabelEditEventArgs)
        If e.Label Is Nothing Then Return
        e.CancelEdit = True
        Dim name_ = e.Label.Trim(), n = DirectCast(_list.Items(e.Item).Tag, VaultNode)
        If name_ = n.Name Then Return
        If name_ = "" OrElse name_.IndexOfAny("\/:*?""<>|".ToCharArray()) >= 0 OrElse name_.EndsWith("."c) OrElse name_.Any(Function(c) c < " "c) OrElse BadNames.IsMatch(name_) Then
            _status.Say(Tr("Windows does not allow this name."), Theme.Danger)
            Return
        End If
        Try
            _store.Rename(n, _folder.FullPath.TrimEnd("\"c) & "\" & name_, False)
            BeginInvoke(Sub() Reload())
        Catch ex As Exception
            _status.Say(ex.Message, Theme.Danger)
        End Try
    End Sub

    Private Sub DeleteSelected()
        Dim nodes = Chosen()
        If nodes.Length = 0 OrElse IsBusy OrElse _store.IsReadOnly Then Return
        Dim what = If(nodes.Length = 1, nodes(0).Name, Tr("{0} items", nodes.Length))
        If Not AskDialog.Ask(Me, Tr("Delete from the vault?"), what & vbLf & Tr("This cannot be undone."), Tr("Delete"), Tr("Cancel"), danger:=True) Then Return
        Try
            For Each n In nodes
                _store.DeleteTree(n)
            Next
            Reload()
        Catch ex As Exception
            Log.Write("Could not delete", ex)
            Reload()
            _status.Say(ex.Message, Theme.Danger)
        End Try
    End Sub
End Class
