Option Strict On

Imports System.Linq
Imports System.Security.Cryptography
Imports System.Text

''' <summary>Password to key (PBKDF2-SHA256) and a simple strength estimate.</summary>
Public Module Passwords

    Public Const Iterations As Integer = 600_000
    Public Const MaxIterations As Integer = 10_000_000
    Public Const MinimumLength As Integer = 8

    Public Function DeriveKey(password As String, salt As Byte(), rounds As Integer) As Byte()
        ' FormC: accented letters give the same bytes however they were typed
        Dim secret = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC))
        Try
            Return Rfc2898DeriveBytes.Pbkdf2(secret, salt, rounds, HashAlgorithmName.SHA256, 32)
        Finally
            CryptographicOperations.ZeroMemory(secret)
        End Try
    End Function

    ''' <summary>0 = too short, 1 = weak, 2 = fair, 3 = good, 4 = strong. A rough guide, not a guarantee.</summary>
    Public Function Strength(password As String) As Integer
        If password Is Nothing OrElse password.Length < MinimumLength Then Return 0
        Dim pool = 0
        If password.Any(Function(c) Char.IsLower(c)) Then pool += 26
        If password.Any(Function(c) Char.IsUpper(c)) Then pool += 26
        If password.Any(Function(c) Char.IsDigit(c)) Then pool += 10
        If password.Any(Function(c) Not Char.IsLetterOrDigit(c)) Then pool += 30
        ' repeated characters and runs like 1234 or abcd count for little
        Dim useful = 1.0
        For i = 1 To password.Length - 1
            Dim stepSize = AscW(password(i)) - AscW(password(i - 1))
            useful += If(Math.Abs(stepSize) <= 1, 0.25, 1.0)
        Next
        useful = Math.Min(useful, password.Distinct().Count() * 1.6)
        Dim bits = useful * Math.Log2(Math.Max(pool, 2))
        If bits < 40 Then Return 1
        If bits < 60 Then Return 2
        If bits < 80 Then Return 3
        Return 4
    End Function
End Module
