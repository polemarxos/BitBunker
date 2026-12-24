Option Strict On

Imports System.Linq

''' <summary>The parts of the self-update that need no network: versions and the checksum list.</summary>
Public Module UpdateLogic
    ''' <summary>"1.2.3", "v1.2.3" or "BitBunker 1.2.3" to a version; 0.0.0 when there is none.</summary>
    Public Function ParseVersion(tag As String) As Version
        Dim m = Text.RegularExpressions.Regex.Match(If(tag, ""), "(\d+)\.(\d+)(?:\.(\d+))?")
        If Not m.Success Then Return New Version(0, 0, 0)
        Return New Version(CInt(m.Groups(1).Value), CInt(m.Groups(2).Value), If(m.Groups(3).Success, CInt(m.Groups(3).Value), 0))
    End Function

    Public Function IsNewer(latest As Version, current As Version) As Boolean
        Return latest IsNot Nothing AndAlso current IsNot Nothing AndAlso latest > current
    End Function

    ''' <summary>The SHA-256 of a file in a "hash  name" list, in lower case; "" when the file is not listed.</summary>
    Public Function HashFromSums(sums As String, name As String) As String
        For Each entry In If(sums, "").Split({vbCr, vbLf}, StringSplitOptions.RemoveEmptyEntries)
            Dim parts = entry.Trim().Split({" "c, vbTab(0)}, 2, StringSplitOptions.RemoveEmptyEntries)
            If parts.Length = 2 AndAlso parts(1).Trim().TrimStart("*"c).Equals(name, StringComparison.OrdinalIgnoreCase) AndAlso
               parts(0).Length = 64 AndAlso parts(0).All(Function(c) Uri.IsHexDigit(c)) Then Return parts(0).ToLowerInvariant()
        Next
        Return ""
    End Function
End Module
