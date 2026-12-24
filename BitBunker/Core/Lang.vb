Imports System.Collections.Generic
Imports System.Globalization

''' <summary>
''' The app's languages. Every visible text is written in English in the code and passed through Tr(); in Greek, Tr()
''' looks it up in Lang.Greek.vb (a missing entry just stays English). Log messages stay English on purpose.
''' The language is chosen at startup (Settings, or Windows' display language) and changes after a restart.
''' </summary>
Partial Public Module Lang

    ''' <summary>"en" or "el".</summary>
    Public Property Current As String = "en"

    Public ReadOnly Property IsGreek As Boolean
        Get
            Return Current = "el"
        End Get
    End Property

    ''' <summary>setting: "" = follow Windows, "en", "el".</summary>
    Public Sub Init(setting As String)
        Dim s As String = If(setting, "").Trim().ToLowerInvariant()
        If s = "" Then s = If(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "el", "el", "en")
        Current = If(s = "el", "el", "en")
    End Sub

    ''' <summary>The text in the current language.</summary>
    Public Function Tr(text As String) As String
        If Current <> "el" OrElse String.IsNullOrEmpty(text) Then Return text
        Dim g As String = Nothing
        Return If(Greek.TryGetValue(text, g), g, text)
    End Function

    ''' <summary>A format text ({0}, {1}...) in the current language, filled in.</summary>
    Public Function Tr(format As String, ParamArray args As Object()) As String
        Return String.Format(CultureInfo.CurrentCulture, Tr(format), args)
    End Function

    ''' <summary>For the tests: the Greek table.</summary>
    Friend Function GreekTable() As IReadOnlyDictionary(Of String, String)
        Return Greek
    End Function
End Module
