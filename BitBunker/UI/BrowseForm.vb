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
    Private ReadOnly _view As New FlatButton("", Look.Normal, "picture")
    ''' <summary>Pictures of photos and videos, made in memory only. Thrown away with the window.</summary>
    Private ReadOnly _thumbs As New Dictionary(Of VaultNode, Bitmap)
    Private ReadOnly _tried As New HashSet(Of VaultNode)
    Private _thumbSource As CancellationTokenSource
    Private _thumbWork As Task = Task.CompletedTask
    ''' <summary>When the vault is open as a drive too: ffmpeg reads videos from there, which is faster and finds more.</summary>
    Public Property DriveLetter As String = ""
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
        _where = New Row(_path, _up, _path, _view)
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
        _list.LargeImageList = New ImageList With {.ImageSize = New Size(ThumbSize, ThumbSize), .ColorDepth = ColorDepth.Depth32Bit}
        AddHandler _list.DrawItem, AddressOf DrawTile
        AddHandler _view.Click, Sub()
                                    AppSettings.Current.Thumbnails = Not AppSettings.Current.Thumbnails
                                    AppSettings.Current.Save()
                                    ShowView()
                                End Sub
        AddHandler _list.HandleCreated, Sub() Spacing()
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
        ShowView(again:=False)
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

    ' ---------- pictures ----------

    Private Shared ReadOnly Property ThumbSize As Integer
        Get
            Return Math.Min(256, Px(120))
        End Get
    End Property

    Private Shared ReadOnly PhotoEndings As New HashSet(Of String)({".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff"}, StringComparer.OrdinalIgnoreCase)
    Private Shared ReadOnly VideoEndings As New HashSet(Of String)({".mp4", ".m4v", ".mov", ".mkv", ".webm", ".avi", ".wmv", ".3gp", ".mpg", ".mpeg", ".ts"}, StringComparer.OrdinalIgnoreCase)

    <Runtime.InteropServices.DllImport("user32.dll")>
    Private Shared Function SendMessage(hWnd As IntPtr, msg As Integer, w As IntPtr, l As IntPtr) As IntPtr
    End Function

    Private Sub Spacing()
        ' LVM_SETICONSPACING: room for the picture and two lines of name
        Dim cx = ThumbSize + Px(28), cy = ThumbSize + Px(40)
        SendMessage(_list.Handle, &H1035, IntPtr.Zero, New IntPtr((cy << 16) Or cx))
    End Sub

    Private Sub ShowView(Optional again As Boolean = True)
        Dim pictures = AppSettings.Current.Thumbnails
        _view.Text = If(pictures, Tr("List"), Tr("Pictures"))
        _view.GlyphName = If(pictures, "file", "picture")
        _view.Width = TextRenderer.MeasureText(_view.Text, _view.Font).Width + Px(46)
        _view.AccessibleName = _view.Text
        _list.View = If(pictures, View.LargeIcon, View.Details)
        If pictures AndAlso _list.IsHandleCreated Then Spacing()
        _where.PerformLayout()
        If again Then Reload()
    End Sub

    Private Sub DrawTile(sender As Object, e As DrawListViewItemEventArgs)
        If _list.View <> View.LargeIcon Then
            e.DrawDefault = False
            Return
        End If
        Dim n = DirectCast(e.Item.Tag, VaultNode), b = e.Bounds, g = e.Graphics
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias
        g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBicubic
        Using back As New SolidBrush(If(e.Item.Selected, Theme.AccentSoft, Theme.Surface))
            g.FillRectangle(back, b)
        End Using
        ' the list gives each tile less room than the spacing: the picture shrinks so one line of name always fits
        Dim lineHeight = TextRenderer.MeasureText("Ag", Theme.Small).Height
        Dim size_ = Math.Max(Px(24), Math.Min(ThumbSize, Math.Min(b.Width - Px(8), b.Height - lineHeight - Px(12))))
        Dim box As New Rectangle(b.X + (b.Width - size_) \ 2, b.Y + Px(4), size_, size_)
        Dim picture As Bitmap = Nothing
        If _thumbs.TryGetValue(n, picture) Then
            Dim k = Math.Min(1.0, size_ / CDbl(Math.Max(picture.Width, picture.Height)))
            Dim w = CInt(picture.Width * k), h = CInt(picture.Height * k)
            Dim place As New Rectangle(box.X + (size_ - w) \ 2, box.Y + (size_ - h) \ 2, w, h)
            g.DrawImage(picture, place)
            Using line As New Pen(Theme.Line)
                g.DrawRectangle(line, place)
            End Using
            If VideoEndings.Contains(Path.GetExtension(n.Name)) Then
                Dim r = Px(26), c As New Point(place.X + place.Width \ 2, place.Y + place.Height \ 2)
                Using dark As New SolidBrush(Color.FromArgb(150, 0, 0, 0)), white As New SolidBrush(Color.White)
                    g.FillEllipse(dark, c.X - r \ 2, c.Y - r \ 2, r, r)
                    g.FillPolygon(white, {New Point(c.X - r \ 6, c.Y - r \ 4), New Point(c.X - r \ 6, c.Y + r \ 4), New Point(c.X + r \ 4, c.Y)})
                End Using
            End If
        Else
            Dim kind = If(n.IsFolder, "folder", If(PhotoEndings.Contains(Path.GetExtension(n.Name)) OrElse VideoEndings.Contains(Path.GetExtension(n.Name)), "picture", "file"))
            Dim s_ = size_ * 0.42F
            Glyph(g, kind, New RectangleF(box.X + (size_ - s_) / 2, box.Y + (size_ - s_) / 2, s_, s_), If(n.IsFolder, Theme.Accent, Theme.Muted))
        End If
        Dim textBox As New Rectangle(b.X + Px(4), box.Bottom + Px(4), b.Width - Px(8), lineHeight)
        TextRenderer.DrawText(g, n.Name, Theme.Small, textBox, Theme.Fore,
                              TextFormatFlags.HorizontalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.SingleLine)
    End Sub

    ''' <summary>Makes the missing pictures of this folder, one after another in the background.</summary>
    Private Sub LoadThumbs()
        If Not AppSettings.Current.Thumbnails Then Return
        Dim wanted = _list.Items.Cast(Of ListViewItem)().Select(Function(i) DirectCast(i.Tag, VaultNode)).
            Where(Function(n) Not n.IsFolder AndAlso Not _tried.Contains(n) AndAlso
                              (PhotoEndings.Contains(Path.GetExtension(n.Name)) OrElse VideoEndings.Contains(Path.GetExtension(n.Name)))).ToList()
        If wanted.Count = 0 Then Return
        _thumbSource?.Cancel()
        _thumbSource = New CancellationTokenSource()
        Dim token = _thumbSource.Token, letter = DriveLetter, previous = _thumbWork
        For Each n In wanted
            _tried.Add(n)
        Next
        _thumbWork = Task.Run(Async Function()
                                  Try
                                      Await previous
                                  Catch
                                  End Try
                                  For Each n In wanted
                                      If token.IsCancellationRequested Then
                                          BeginInvoke(Sub() _tried.ExceptWith(wanted.Where(Function(x) Not _thumbs.ContainsKey(x))))
                                          Return
                                      End If
                                      Dim picture As Bitmap = Nothing
                                      Try
                                          picture = Thumbnails.Make(_store, n, ThumbSize, letter, token)
                                      Catch ex As Exception
                                          ' not a picture after all, damaged, or the vault was locked: the plain icon stays
                                      End Try
                                      If picture Is Nothing Then Continue For
                                      If IsDisposed OrElse Disposing Then
                                          picture.Dispose()
                                          Return
                                      End If
                                      Try
                                          BeginInvoke(Sub()
                                                          If IsDisposed Then
                                                              picture.Dispose()
                                                              Return
                                                          End If
                                                          _thumbs(n) = picture
                                                          _list.Invalidate()
                                                      End Sub)
                                      Catch ex As InvalidOperationException
                                          picture.Dispose()
                                          Return
                                      End Try
                                  Next
                              End Function)
    End Sub

    Friend Sub ShowViewForTest()
        ShowView()
    End Sub

    Friend ReadOnly Property ThumbCountForTest As Integer
        Get
            Return _thumbs.Count
        End Get
    End Property

    Friend Function ThumbsForTest() As Task
        Return _thumbWork
    End Function

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        _thumbSource?.Cancel()
        For Each b In _thumbs.Values
            b.Dispose()
        Next
        _thumbs.Clear()
        MyBase.OnFormClosed(e)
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
        _path.Say(VaultsPage.TitleOf(_store.Folder) & If(_folder.Parent Is Nothing, "", _folder.FullPath.Replace("\", "  ›  ")))
        _status.Say(If(_list.Items.Count = 0 AndAlso Not _store.IsReadOnly, Tr("This folder is empty. Drop files here to add them."), Tr("{0} items", _list.Items.Count)), Color.Empty)
        RefreshButtons()
        LoadThumbs()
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
