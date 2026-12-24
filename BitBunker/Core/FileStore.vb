Option Strict On
Option Explicit On

Imports System.IO
Imports System.Linq
Imports System.Threading

''' <summary>Something with files inside that can be shown as a drive or in the app: a vault or a .sec folder. Read-only unless it says otherwise.</summary>
Public MustInherit Class FileStore
    Implements IDisposable

    Public MustOverride ReadOnly Property Folder As String
    Public ReadOnly Property Root As VaultNode
    Public Property IsReadOnly As Boolean
    ''' <summary>Set when part of the file list could not be read; the vault then opens read-only.</summary>
    Public Property Damaged As Boolean
    Public Property LastUsed As DateTime = DateTime.UtcNow
    ''' <summary>Files (not folders) some program has open right now.</summary>
    Public MustOverride ReadOnly Property OpenFiles As Integer

    Protected Sub New(root As VaultNode)
        Me.Root = root
    End Sub

    ''' <summary>A file or folder by path ("\Photos\a.jpg"; upper/lower case does not matter), or Nothing.</summary>
    Public MustOverride Function Find(path_ As String) As VaultNode
    Public MustOverride Function List(folder As VaultNode) As VaultNode()
    ''' <summary>Every OpenNode needs a CloseNode.</summary>
    Public MustOverride Sub OpenNode(n As VaultNode)
    Public MustOverride Sub CloseNode(n As VaultNode)
    Public MustOverride Function Read(n As VaultNode, offset As Long, buffer As Byte(), start As Integer, count As Integer) As Integer
    Public MustOverride Sub Dispose() Implements IDisposable.Dispose

    Private Shared Function Refuse() As Exception
        Return New UnauthorizedAccessException(Tr("The vault is open as read-only."))
    End Function
    Public Overridable Function CreateNode(path_ As String, isFolder As Boolean, Optional attributes As UInteger = 0) As VaultNode
        Throw Refuse()
    End Function
    Public Overridable Sub Write(n As VaultNode, offset As Long, buffer As Byte(), start As Integer, count As Integer)
        Throw Refuse()
    End Sub
    Public Overridable Sub Append(n As VaultNode, buffer As Byte(), start As Integer, count As Integer)
        Throw Refuse()
    End Sub
    Public Overridable Sub SetSize(n As VaultNode, size As Long)
        Throw Refuse()
    End Sub
    Public Overridable Sub SetInfo(n As VaultNode, attributes As UInteger?, created As Long?, modified As Long?, Optional accessed As Long? = Nothing)
        Throw Refuse()
    End Sub
    Public Overridable Sub Delete(n As VaultNode)
        Throw Refuse()
    End Sub
    Public Overridable Sub DeleteTree(n As VaultNode)
        Throw Refuse()
    End Sub
    Public Overridable Sub Rename(n As VaultNode, newPath As String, replace As Boolean)
        Throw Refuse()
    End Sub
    Public Overridable Sub Flush(n As VaultNode)
    End Sub
    Public Overridable Sub Sync()
    End Sub

    Public Function Totals() As (Files As Integer, Folders As Integer, Bytes As Long)
        Dim t As (Files As Integer, Folders As Integer, Bytes As Long) = (0, 0, 0L)
        For Each n In List(Root)
            Count(n, t)
        Next
        Return t
    End Function

    Private Sub Count(n As VaultNode, ByRef t As (Files As Integer, Folders As Integer, Bytes As Long))
        If Not n.IsFolder Then
            t.Files += 1
            t.Bytes += n.Size
            Return
        End If
        t.Folders += 1
        For Each child In List(n)
            Count(child, t)
        Next
    End Sub

    ''' <summary>Copies a file or folder out of the vault into a folder on the disk; never overwrites.</summary>
    Public Sub Export(n As VaultNode, targetFolder As String, progress As IProgress(Of Long), token As CancellationToken)
        Dim done = 0L
        ExportInto(n, targetFolder, progress, token, done)
    End Sub

    Private Sub ExportInto(n As VaultNode, targetFolder As String, progress As IProgress(Of Long), token As CancellationToken, ByRef done As Long)
        token.ThrowIfCancellationRequested()
        Dim dest = Path.Combine(targetFolder, n.Name), i = 2
        While File.Exists(dest) OrElse Directory.Exists(dest)
            dest = Path.Combine(targetFolder, Path.GetFileNameWithoutExtension(n.Name) & " (" & i & ")" & Path.GetExtension(n.Name))
            i += 1
        End While
        If n.IsFolder Then
            Directory.CreateDirectory(dest)
            For Each child In List(n)
                ExportInto(child, dest, progress, token, done)
            Next
            Directory.SetLastWriteTimeUtc(dest, DateTime.FromFileTimeUtc(n.Modified))
        Else
            Dim complete = False
            Try
                OpenNode(n)
                Try
                    Using fs As New FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1)
                        Dim buffer((1 << 20) - 1) As Byte, pos = 0L
                        Dim got = Read(n, pos, buffer, 0, buffer.Length)
                        While got > 0
                            token.ThrowIfCancellationRequested()
                            fs.Write(buffer, 0, got)
                            pos += got
                            done += got
                            progress?.Report(done)
                            got = Read(n, pos, buffer, 0, buffer.Length)
                        End While
                    End Using
                Finally
                    CloseNode(n)
                End Try
                File.SetLastWriteTimeUtc(dest, DateTime.FromFileTimeUtc(n.Modified))
                complete = True
            Finally
                If Not complete AndAlso File.Exists(dest) Then File.Delete(dest)
            End Try
        End If
        If OperatingSystem.IsWindows() Then
            Dim keep = CType(n.Attributes, FileAttributes) And (FileAttributes.Hidden Or FileAttributes.System Or FileAttributes.ReadOnly)
            If keep <> 0 Then File.SetAttributes(dest, File.GetAttributes(dest) Or keep)
        End If
    End Sub
End Class
