Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports Xunit

Public Class VaultStoreTests
    Private Const Pw As String = "Κωδικός1"

    Private Shared Function NewVault(t As TempDir) As VaultStore
        VaultStore.Create(t.P("v"), Pw)
        Return VaultStore.Open(t.P("v"), Pw)
    End Function
    ''' <summary>The file list in use; the other one belongs to the unused second password and is almost empty.</summary>
    Private Shared Function Used(folder As String) As String
        Return Directory.GetFiles(folder, "index*").OrderByDescending(Function(f) New FileInfo(f).Length).First()
    End Function
    Private Shared Sub Put(s As VaultStore, path As String, data As Byte())
        Dim n = If(s.Find(path), s.CreateNode(path, False))
        s.OpenNode(n) : s.Write(n, 0, data, 0, data.Length) : s.CloseNode(n)
    End Sub
    Private Shared Function GetAll(s As VaultStore, path As String) As Byte()
        Dim n = s.Find(path), b(CInt(n.Size) - 1) As Byte
        s.OpenNode(n)
        Try
            Assert.Equal(b.Length, s.Read(n, 0, b, 0, b.Length + 0))
        Finally
            s.CloseNode(n)
        End Try
        Return b
    End Function

    <Fact> Public Sub KeepsEverythingAfterReopening()
        Using t As New TempDir()
            Dim data = RandomNumberGenerator.GetBytes(200_001)
            Using s = NewVault(t)
                s.CreateNode("\Φωτο", True) : Put(s, "\Φωτο\Α.jpg", data)
                s.SetInfo(s.Find("\Φωτο\Α.jpg"), 2UI, 111, 222)
            End Using
            Using s = VaultStore.Open(t.P("v"), Pw)
                Dim n = s.Find("\φωτο\α.JPG")
                Assert.Equal("Α.jpg", n.Name) : Assert.Equal(222L, n.Modified) : Assert.Equal(2UI, n.Attributes)
                Assert.Equal(data, GetAll(s, "\Φωτο\Α.jpg"))
            End Using
            ' nothing readable on the disk
            For Each f In Directory.GetFiles(t.P("v"), "*", SearchOption.AllDirectories)
                Dim raw = File.ReadAllBytes(f)
                Assert.True(raw.AsSpan().IndexOf(Encoding.Unicode.GetBytes("Φωτο")) < 0 AndAlso raw.AsSpan().IndexOf(data.AsSpan(1000, 32)) < 0)
            Next
        End Using
    End Sub

    <Fact> Public Sub WrongPasswordAndChange()
        Using t As New TempDir()
            Using s = NewVault(t)
                Put(s, "\a", {1, 2, 3})
                Assert.Throws(Of VaultException)(Sub() VaultStore.Open(t.P("v"), Pw))      ' already open
            End Using
            Assert.ThrowsAny(Of CryptographicException)(Sub() VaultStore.Open(t.P("v"), "λάθος"))
            VaultStore.ChangePassword(t.P("v"), Pw, "νέος κωδικός")
            Assert.ThrowsAny(Of CryptographicException)(Sub() VaultStore.Open(t.P("v"), Pw))
            File.Delete(t.P("v", "vault.key"))                                              ' the copy is enough
            Using s = VaultStore.Open(t.P("v"), "νέος κωδικός")
                Assert.Equal({1, 2, 3}, GetAll(s, "\a").Select(Function(b) CInt(b)))
            End Using
        End Using
    End Sub

    ''' <summary>Thousands of random operations, compared with a plain copy in memory, with crashes in between.</summary>
    <Theory> <InlineData(1)> <InlineData(2)> <InlineData(3)> <InlineData(4)>
    Public Sub RandomOperationsMatchAModel(seed As Integer)
        Using t As New TempDir()
            Dim rnd As New Random(seed), model As New Dictionary(Of String, Byte())(StringComparer.OrdinalIgnoreCase)
            Dim s = NewVault(t)
            For i = 1 To 3000
                Dim name = "\f" & rnd.Next(12), n = s.Find(name)
                Assert.Equal(model.ContainsKey(name), n IsNot Nothing)
                If n Is Nothing Then
                    n = s.CreateNode(name, False) : model(name) = {}
                End If
                Dim cur = model(name)
                Select Case rnd.Next(12)
                    Case 0 To 4
                        Dim off = rnd.Next(cur.Length + 40_000), d(rnd.Next(1, 90_000) - 1) As Byte : rnd.NextBytes(d)
                        s.OpenNode(n) : s.Write(n, off, d, 0, d.Length) : s.CloseNode(n)
                        If cur.Length < off + d.Length Then Array.Resize(cur, off + d.Length)
                        d.CopyTo(cur, off) : model(name) = cur
                    Case 5 To 6
                        Dim size = rnd.Next(150_000)
                        s.SetSize(n, size) : Array.Resize(cur, size) : model(name) = cur
                    Case 7
                        s.Delete(n) : model.Remove(name)
                    Case 8
                        Dim target = "\f" & rnd.Next(12)
                        If target <> name Then
                            s.Rename(n, target, True) : model(target) = cur : model.Remove(name)
                        End If
                    Case 9 To 10
                        Dim off = rnd.Next(cur.Length + 10), b(rnd.Next(1, 70_000) - 1) As Byte
                        s.OpenNode(n)
                        Dim got = s.Read(n, off, b, 0, b.Length) : s.CloseNode(n)
                        Assert.Equal(Math.Max(0, Math.Min(b.Length, cur.Length - off)), got)
                        Assert.True(b.AsSpan(0, got).SequenceEqual(cur.AsSpan(Math.Min(off, cur.Length), got)))
                    Case 11
                        If rnd.Next(12) = 0 Then
                            If rnd.Next(2) = 0 Then
                                s.Dispose()
                            Else
                                ' "crash": copy the vault as it is on the disk and go on with the copy
                                s.Sync()
                                CopyDir(t.P("v"), t.P("v2")) : s.Dispose()
                                Directory.Delete(t.P("v"), True) : Directory.Move(t.P("v2"), t.P("v"))
                            End If
                            s = VaultStore.Open(t.P("v"), Pw)
                            Assert.False(s.Damaged)
                        End If
                End Select
            Next
            s.Dispose()
            s = VaultStore.Open(t.P("v"), Pw)
            Assert.Equal(model.Keys.OrderBy(Function(k) k), s.List(s.Root).Select(Function(n) "\" & n.Name).OrderBy(Function(k) k))
            For Each k In model
                Assert.True(GetAll(s, k.Key).AsSpan().SequenceEqual(k.Value), k.Key)
            Next
            s.Dispose()
            ' deleted files leave nothing behind
            Assert.True(Directory.GetFiles(t.P("v", "data"), "*", SearchOption.AllDirectories).Length <= model.Count)
        End Using
    End Sub

    Private Shared Sub CopyDir(a As String, b As String)
        Directory.CreateDirectory(b)
        For Each d In Directory.GetDirectories(a, "*", SearchOption.AllDirectories)
            Directory.CreateDirectory(d.Replace(a, b))
        Next
        For Each f In Directory.GetFiles(a, "*", SearchOption.AllDirectories)
            If Path.GetFileName(f) <> "vault.lock" Then File.Copy(f, f.Replace(a, b))
        Next
    End Sub

    ''' <summary>A power cut can end the journal at any byte: every length must open and hold a state that really existed.</summary>
    <Fact> Public Sub JournalCutAnywhereOpens()
        Using t As New TempDir()
            Using s = NewVault(t)
                For i = 0 To 5
                    s.CreateNode("\d" & i, True)
                Next
                s.Rename(s.Find("\d0"), "\moved", False) : s.Delete(s.Find("\d1"))
            End Using
            Dim idx = Used(t.P("v")), raw = File.ReadAllBytes(idx), last = 0
            Dim snapshot = 12 + 32 + 5
            For cut = snapshot To raw.Length Step 7
                File.WriteAllBytes(idx, raw.Take(cut).ToArray())
                Using s = VaultStore.Open(t.P("v"), Pw)
                    Assert.False(s.Damaged)
                    s.CreateNode("\after", True)          ' and it still takes changes
                End Using
                Using s = VaultStore.Open(t.P("v"), Pw)
                    Assert.NotNull(s.Find("\after"))
                End Using
            Next
        End Using
    End Sub

    <Fact> Public Sub DamageInTheMiddleOpensReadOnly()
        Using t As New TempDir()
            Using s = NewVault(t)
                For i = 0 To 5
                    s.CreateNode("\d" & i, True)
                Next
            End Using
            Dim idx = Used(t.P("v")), raw = File.ReadAllBytes(idx)
            raw(raw.Length \ 2) = raw(raw.Length \ 2) Xor CByte(8) : File.WriteAllBytes(idx, raw)
            Using s = VaultStore.Open(t.P("v"), Pw)
                Assert.True(s.Damaged AndAlso s.IsReadOnly)
                Assert.NotNull(s.Find("\d0"))
                Assert.Throws(Of UnauthorizedAccessException)(Sub() s.CreateNode("\x", True))
            End Using
            Assert.Equal(raw, File.ReadAllBytes(idx))
        End Using
    End Sub

    <Fact> Public Sub SwappedOrChangedContentsAreRefused()
        Using t As New TempDir()
            Using s = NewVault(t)
                Put(s, "\a", RandomNumberGenerator.GetBytes(100_000)) : Put(s, "\b", RandomNumberGenerator.GetBytes(100_000))
            End Using
            Dim files = Directory.GetFiles(t.P("v", "data"), "*", SearchOption.AllDirectories)
            Dim a = File.ReadAllBytes(files(0)), b = File.ReadAllBytes(files(1))
            File.WriteAllBytes(files(0), b) : b(50_000) = b(50_000) Xor CByte(1) : File.WriteAllBytes(files(1), b)
            Using s = VaultStore.Open(t.P("v"), Pw)
                Assert.ThrowsAny(Of CryptographicException)(Sub() GetAll(s, "\a"))
                Assert.ThrowsAny(Of CryptographicException)(Sub() GetAll(s, "\b"))
            End Using
        End Using
    End Sub

    <Fact> Public Sub DeletedWhileOpenKeepsWorking()
        Using t As New TempDir()
            Using s = NewVault(t)
                Put(s, "\a", {1, 2, 3})
                Dim n = s.Find("\a"), b(2) As Byte
                s.OpenNode(n) : s.Delete(n)
                Assert.Null(s.Find("\a"))
                Assert.Equal(3, s.Read(n, 0, b, 0, 3))
                Put(s, "\a", {9})
                s.CloseNode(n)
                Assert.Equal(1, GetAll(s, "\a").Length)
                Assert.Single(Directory.GetFiles(t.P("v", "data"), "*", SearchOption.AllDirectories))
            End Using
        End Using
    End Sub

    <Fact> Public Sub FolderRules()
        Using t As New TempDir()
            Using s = NewVault(t)
                s.CreateNode("\a", True) : s.CreateNode("\a\b", True) : s.CreateNode("\f", False)
                Assert.Throws(Of IOException)(Sub() s.Rename(s.Find("\a"), "\a\b\c", False))
                Assert.Throws(Of IOException)(Sub() s.Delete(s.Find("\a")))
                Assert.Throws(Of IOException)(Sub() s.Rename(s.Find("\f"), "\a", True))
                Assert.Throws(Of IOException)(Sub() s.CreateNode("\A", True))
                s.Rename(s.Find("\a"), "\A", False)
                Assert.Equal("A", s.Find("\a").Name) : Assert.NotNull(s.Find("\a\b"))
                s.DeleteTree(s.Find("\a"))
                Assert.Equal((1, 0, 0L), s.Totals())
            End Using
        End Using
    End Sub

    <Fact> Public Sub ImportExportRoundTrip()
        Using t As New TempDir()
            Dim src = t.Sample()
            Using s = NewVault(t)
                s.Import(src, s.Root, Nothing, Nothing) : s.Import(src, s.Root, Nothing, Nothing)
                Assert.NotNull(s.Find("\src (2)"))
                Directory.CreateDirectory(t.P("out")) : s.Export(s.Find("\src"), t.P("out"), Nothing, Nothing)
                Assert.Equal(TempDir.Snap(src), TempDir.Snap(t.P("out", "src")))
                Dim before = s.Totals()
                Assert.Throws(Of OperationCanceledException)(Sub() s.Import(t.P("src", "empty"), s.Root, Nothing, New CancellationToken(True)))
                Assert.Equal(before, s.Totals())
            End Using
        End Using
    End Sub

    <Fact> Public Sub ManyThreads()
        Using t As New TempDir()
            Using s = NewVault(t)
                Dim stop_ As New CancellationTokenSource()
                Dim syncer = Task.Run(Sub()
                                          While Not stop_.IsCancellationRequested
                                              s.Sync() : Thread.Sleep(1)
                                          End While
                                      End Sub)
                Parallel.For(0, 8, Sub(k)
                                       For i = 0 To 40
                                           Dim d = Enumerable.Repeat(CByte(k * 16 + i Mod 16), 50_000 + i).ToArray()
                                           Put(s, $"\t{k}_{i}", d)
                                           Assert.True(GetAll(s, $"\t{k}_{i}").AsSpan().SequenceEqual(d))
                                       Next
                                   End Sub)
                stop_.Cancel() : syncer.Wait()
                Assert.Equal(8 * 41, s.Totals().Files)
            End Using
        End Using
    End Sub

    <Fact> Public Sub SnapshotKeepsAll()
        Using t As New TempDir()
            Using s = NewVault(t)
                For i = 0 To 4000
                    s.CreateNode("\folder with a longer name " & i, True)
                Next
            End Using
            Assert.EndsWith(".2", Used(t.P("v")))
            Using s = VaultStore.Open(t.P("v"), Pw)
                Assert.Equal(4001, s.Totals().Folders)
            End Using
        End Using
    End Sub
End Class
