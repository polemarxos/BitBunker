Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Progress of a running job with a cancel button, and afterwards its result.</summary>
Public Class JobCard
    Inherits Card
    Private ReadOnly _title As New TextLine("", Theme.Bold)
    Private ReadOnly _bar As New Progress_()
    Private ReadOnly _detail As New TextLine("", Theme.Small, True)
    Private ReadOnly _cancel As New FlatButton(Tr("Cancel"))
    Private ReadOnly _show As New FlatButton(Tr("Show in folder"), Look.Normal, "folder")
    Private ReadOnly _cancelRow As Row, _showRow As Row
    Private _source As CancellationTokenSource
    Private _path As String = ""
    Private _next As Long

    Public Sub New()
        _cancelRow = New Row(Nothing, _cancel) With {.ToRight = True}
        _showRow = New Row(Nothing, _show)
        AddAll(_title, _bar, _detail, _cancelRow, _showRow)
        AddHandler _cancel.Click, Sub()
                                      _cancel.Enabled = False
                                      _source?.Cancel()
                                  End Sub
        AddHandler _show.Click, Sub() Shell.Reveal(_path)
    End Sub

    Public Function Start(title As String) As CancellationToken
        _source?.Dispose()
        _source = New CancellationTokenSource()
        Tint = Color.Empty
        _cancel.Enabled = True
        _bar.Value = 0
        Show_(_bar, True) : Show_(_cancelRow, True) : Show_(_showRow, False)
        _detail.Say("")
        _title.Say(title)
        Return _source.Token
    End Function

    ''' <summary>The same for a download, where the size is known only after it has started.</summary>
    Public Function Loader(title As String) As IProgress(Of (Done As Long, Total As Long))
        Return New Progress(Of (Done As Long, Total As Long))(Sub(p)
                                                                  If Environment.TickCount64 < _next OrElse _source Is Nothing Then Return
                                                                  _next = Environment.TickCount64 + 60
                                                                  _title.Say(title)
                                                                  _bar.Value = If(p.Total <= 0, 0, p.Done / p.Total)
                                                                  _detail.Say(Tr("{0} of {1}", Fmt.Bytes(p.Done), Fmt.Bytes(p.Total)))
                                                              End Sub)
    End Function

    ''' <summary>A progress reporter that updates the bar at most every 60 ms.</summary>
    Public Function Reporter(title As String, total As Long) As IProgress(Of Long)
        Return New Progress(Of Long)(Sub(done)
                                         If Environment.TickCount64 < _next OrElse _source Is Nothing Then Return
                                         _next = Environment.TickCount64 + 60
                                         _title.Say(title)
                                         _bar.Value = If(total <= 0, 0, done / total)
                                         _detail.Say(Tr("{0} of {1}", Fmt.Bytes(Math.Min(done, total)), Fmt.Bytes(total)))
                                     End Sub)
    End Function

    Public Sub Done(title As String, detail As String, color_ As Color, Optional path_ As String = "")
        _source?.Dispose()
        _source = Nothing
        Tint = color_
        _path = path_
        Show_(_bar, False) : Show_(_cancelRow, False) : Show_(_showRow, path_ <> "")
        _title.Say(title, color_)
        _detail.Say(detail)
        Invalidate(True)
    End Sub

    Public Sub CancelNow()
        _source?.Cancel()
    End Sub

    Public Shared Sub CheckSpace(target As String, needed As Long)
        Try
            Dim d As New DriveInfo(Path.GetPathRoot(Path.GetFullPath(target)))
            If d.AvailableFreeSpace < needed + needed \ 100 + (1L << 20) Then Throw New IOException(Tr("There is not enough free space on {0}: {1} are needed.", d.Name, Fmt.Bytes(needed)))
        Catch ex As ArgumentException
            ' a network path: Windows will say so if it gets full
        End Try
    End Sub
End Class
