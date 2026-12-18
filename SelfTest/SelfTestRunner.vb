Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Public Module SelfTestRunner
    Private _pass As Integer
    Private _fail As Integer
    Private ReadOnly _lines As New List(Of String)()
    Private Sub Check(name As String, ok As Boolean, detail As String)
        If ok Then _pass += 1 Else _fail += 1
        _lines.Add(If(ok, "PASS", "FAIL") & ": " & name & If(detail = "", "", " (" & detail & ")"))
    End Sub
    Public Function Run(outDir As String) As Integer
        _pass = 0 : _fail = 0 : _lines.Clear()
        Try

            Dim entries = CoreEngine.ParseCompose(CoreEngine.SampleText())
            Check("portsを4件解析", entries.Count = 4, entries.Count & "件")
            Check("サービス名を取得", entries(0).Service = "web", entries(0).Service)
            Check("127.0.0.1はローカルのみ", CoreEngine.ScopeLabel(entries(1)).Contains("ローカルのみ"), "")
            Check("IP指定なしは全公開", CoreEngine.ScopeLabel(entries(0)).Contains("全インターフェース"), "")
            Dim diag = String.Join(vbLf, CoreEngine.Diagnose(entries))
            Check("8080衝突を検出", diag.Contains("衝突") AndAlso diag.Contains("8080"), "")
            Check("公開範囲警告", diag.Contains("公開範囲"), "")
            Check("特権ポート警告(53)", diag.Contains("特権ポート"), "")
            Check("udpを解析", entries(3).Protocol = "udp", entries(3).Protocol)
            Dim range = CoreEngine.ParseSpec("svc", "9000-9002:9000-9002")
            Check("ポート範囲を解析", range IsNot Nothing AndAlso range.HostPortEnd = 9002, "")
            Check("不正specはNothing", CoreEngine.ParseSpec("svc", "abc") Is Nothing, "")
            Check("空入力は案内", CoreEngine.ProcessText("").Contains("空"), "")
            Check("実操作しない旨を表示", CoreEngine.ProcessText(CoreEngine.SampleText()).Contains("操作は行っていません"), "")

        Catch ex As Exception
            Check("例外なし", False, ex.Message)
        End Try
        _lines.Insert(0, "Docker公開ポート点検工房(無料版) selftest: " & _pass & "/" & (_pass + _fail) & " 合格")
        Try
            Directory.CreateDirectory(outDir)
            File.WriteAllLines(Path.Combine(outDir, "selftest-report.txt"), _lines, New UTF8Encoding(False))
        Catch
        End Try
        For Each line In _lines
            Console.WriteLine(line)
        Next
        Return If(_fail = 0, 0, 1)
    End Function
End Module
