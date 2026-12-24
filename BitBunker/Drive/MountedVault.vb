Option Strict On

Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Runtime.CompilerServices
Imports System.Threading

''' <summary>An unlocked vault: open in the app and, when WinFsp is there, as a drive letter.</summary>
Public NotInheritable Class MountedVault
    Implements IDisposable

    Public ReadOnly Property Store As VaultStore
    Public ReadOnly Property Letter As String = ""
    Private ReadOnly _timer As Timer
    Private _host As IDisposable

    Public ReadOnly Property IsDrive As Boolean
        Get
            Return _host IsNot Nothing
        End Get
    End Property

    ''' <summary>letter "" = only inside the app, without a drive.</summary>
    Public Sub New(store As VaultStore, letter As String)
        Me.Store = store
        If letter <> "" Then
            MountDrive(letter, Path.GetFileName(store.Folder))
            Me.Letter = letter
        End If
        _timer = New Timer(Sub()
                               Try
                                   store.Sync()
                               Catch ex As Exception
                                   Log.Write("Could not save to the disk (will try again)", ex)
                               End Try
                           End Sub, Nothing, 5000, 5000)
    End Sub

    ' WinFsp's library is only touched from here, so the app also runs where it is not installed
    <MethodImpl(MethodImplOptions.NoInlining)>
    Private Sub MountDrive(letter As String, label As String)
        Dim host As New Fsp.FileSystemHost(New VaultDrive(Store, label))
        Dim status = host.Mount(letter & ":", Nothing, False, 0)
        If status < 0 Then
            host.Dispose()
            Throw New IOException(Tr("Windows could not make drive {0} (code {1}).", letter & ":", status.ToString("X8")))
        End If
        _host = host
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        Using done As New ManualResetEvent(False)
            If _timer IsNot Nothing AndAlso _timer.Dispose(done) Then done.WaitOne(10000)
        End Using
        _host?.Dispose()          ' unmounts; Windows writes its cached changes first
        _host = Nothing
        Store.Dispose()
    End Sub

    ''' <summary>Free letters, V first.</summary>
    Public Shared Function FreeLetters() As List(Of String)
        Dim used = Environment.GetLogicalDrives().Select(Function(d) d.Substring(0, 1).ToUpperInvariant()).ToHashSet()
        Return "VWXYZDEFGHIJKLMNOPQRSTU".Select(Function(c) c.ToString()).Where(Function(c) Not used.Contains(c)).ToList()
    End Function
End Class
