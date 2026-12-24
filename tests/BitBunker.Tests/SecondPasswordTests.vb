Imports System.IO
Imports System.Linq
Imports System.Security.Cryptography
Imports Xunit

Public Class SecondPasswordTests
    Private Const Main As String = "main password", Second As String = "δεύτερος κωδικός"

    Private Shared Sub Put(folder As String, password As String, name As String, value As Byte)
        Using s = VaultStore.Open(folder, password)
            Dim n = s.CreateNode(name, False), data = Enumerable.Repeat(value, 100_000).ToArray()
            s.OpenNode(n) : s.Write(n, 0, data, 0, data.Length) : s.CloseNode(n)
        End Using
    End Sub

    Private Shared Sub Expect(folder As String, password As String, name As String, value As Byte)
        Using s = VaultStore.Open(folder, password)
            Assert.False(s.Damaged)
            Assert.Equal({name}, s.List(s.Root).Select(Function(n) n.Name))
            Dim b(99_999) As Byte
            Assert.Equal(b.Length, s.Read(s.Find("\" & name), 0, b, 0, b.Length))
            Assert.All(b, Sub(x) Assert.Equal(value, x))
        End Using
    End Sub

    ''' <summary>Several times, because the two places in the key file are chosen at random.</summary>
    <Theory> <InlineData(1)> <InlineData(2)> <InlineData(3)> <InlineData(4)>
    Public Sub EachPasswordOpensItsOwnFiles(round As Integer)
        Using t As New TempDir()
            Dim v = t.P("v")
            VaultStore.Create(v, Main)
            Put(v, Main, "real.txt", 1)
            VaultStore.SetSecondPassword(v, Main, Second)
            Using s = VaultStore.Open(v, Second)
                Assert.Empty(s.List(s.Root))
            End Using
            Put(v, Second, "harmless.txt", 2)
            Expect(v, Main, "real.txt", 1) : Expect(v, Second, "harmless.txt", 2)
            ' a new second password keeps the second files
            VaultStore.SetSecondPassword(v, Main, "third password")
            Assert.Throws(Of CryptographicException)(Sub() VaultStore.Open(v, Second))
            Expect(v, "third password", "harmless.txt", 2)
            ' each password can be changed by itself, but never to the other one
            VaultStore.ChangePassword(v, Main, "main password 2") : VaultStore.ChangePassword(v, "third password", Second)
            Expect(v, "main password 2", "real.txt", 1) : Expect(v, Second, "harmless.txt", 2)
            Assert.Throws(Of ArgumentException)(Sub() VaultStore.ChangePassword(v, "main password 2", Second))
            Assert.Throws(Of ArgumentException)(Sub() VaultStore.SetSecondPassword(v, Main, Main))
            Assert.Throws(Of CryptographicException)(Sub() VaultStore.SetSecondPassword(v, Main, "whatever 1"))
            Expect(v, "main password 2", "real.txt", 1) : Expect(v, Second, "harmless.txt", 2)
        End Using
    End Sub

    ''' <summary>A vault without a second password has the same files, of the same size, as one that just got one.</summary>
    <Fact> Public Sub NothingShowsThatThereIsASecondPassword()
        Using t As New TempDir()
            VaultStore.Create(t.P("a"), Main) : VaultStore.Create(t.P("b"), Main)
            VaultStore.SetSecondPassword(t.P("b"), Main, Second)
            Dim look = Function(folder As String) Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(Function(f) Path.GetFileName(f) & " " & New FileInfo(f).Length).OrderBy(Function(x) x).ToArray()
            Assert.Equal(look(t.P("a")), look(t.P("b")))
        End Using
    End Sub

    ''' <summary>A vault made by the first test builds (one key) still opens, and can get a second password.</summary>
    <Fact> Public Sub VaultsOfTheTestBuildsStillWork()
        Using t As New TempDir()
            Dim v = t.P("v")
            VaultStore.Create(v, Main)
            Dim salt = RandomNumberGenerator.GetBytes(32), nonce = RandomNumberGenerator.GetBytes(12), key = RandomNumberGenerator.GetBytes(32), tag(15) As Byte, locked(31) As Byte
            Dim head = System.Text.Encoding.ASCII.GetBytes("KVKY").Concat({CByte(1)}).Concat(BitConverter.GetBytes(Passwords.Iterations)).Concat(salt).ToArray()
            Using a As New AesGcm(Passwords.DeriveKey(Main, salt, Passwords.Iterations), 16)
                a.Encrypt(nonce, key, locked, tag, head)
            End Using
            For Each name In {"vault.key", "vault.key.bak"}
                File.WriteAllBytes(Path.Combine(v, name), head.Concat(nonce).Concat(tag).Concat(locked).ToArray())
            Next
            ' the list has to belong to this key: opening finds a list it cannot read, which proves the key was accepted
            Assert.Throws(Of VaultException)(Sub() VaultStore.Open(v, Main))
            Assert.Throws(Of CryptographicException)(Sub() VaultStore.Open(v, Second))
            VaultStore.SetSecondPassword(v, Main, Second)
            Put(v, Second, "harmless.txt", 2)
            Expect(v, Second, "harmless.txt", 2)
        End Using
    End Sub
End Class
