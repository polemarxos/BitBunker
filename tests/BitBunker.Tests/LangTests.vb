Imports System.IO
Imports System.Linq
Imports System.Runtime.CompilerServices
Imports System.Text.RegularExpressions
Imports Xunit

Public Class LangTests
    Private Shared Function Here(<CallerFilePath> Optional file_ As String = "") As String
        Return Path.GetDirectoryName(file_)
    End Function

    ''' <summary>Every text in the code has a Greek one with the same placeholders, and no Greek one is left over.</summary>
    <Fact> Public Sub EveryTextIsTranslated()
        Dim app = Path.Combine(Here(), "..", "..", "BitBunker")
        Dim used = Directory.GetFiles(app, "*.vb", SearchOption.AllDirectories).Where(Function(f) Not f.Contains(Path.DirectorySeparatorChar & "obj" & Path.DirectorySeparatorChar)).
            SelectMany(Function(f) Regex.Matches(File.ReadAllText(f), "\bTr\(""((?:[^""]|"""")*)""").Select(Function(m) m.Groups(1).Value.Replace("""""", """"))).ToHashSet()
        Dim table = Lang.GreekTable()
        Assert.True(used.Count > 100)
        Assert.Empty(used.Where(Function(t) Not table.ContainsKey(t)))
        Assert.Empty(table.Keys.Where(Function(t) Not used.Contains(t)))
        For Each p In table
            Assert.Equal(Regex.Matches(p.Key, "\{\d\}").Select(Function(m) m.Value).OrderBy(Function(x) x), Regex.Matches(p.Value, "\{\d\}").Select(Function(m) m.Value).OrderBy(Function(x) x))
        Next
    End Sub
End Class
