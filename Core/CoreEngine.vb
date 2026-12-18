Imports System
Imports System.Collections.Generic
Imports System.Text.RegularExpressions
' Docker Composeのports解析と診断。実際のDocker操作・外部送信は行わない(貼り付けテキストの解析のみ)。
Public Class PortEntry
    Public Property Service As String = ""
    Public Property HostIp As String = ""
    Public Property HostPort As Integer
    Public Property HostPortEnd As Integer
    Public Property ContainerPort As Integer
    Public Property Protocol As String = "tcp"
    Public Property Raw As String = ""
End Class
Public Module CoreEngine
    Public Function SampleText() As String
        Return "services:" & vbCrLf &
               "  web:" & vbCrLf &
               "    image: nginx:alpine" & vbCrLf &
               "    ports:" & vbCrLf &
               "      - ""8080:80""" & vbCrLf &
               "      - ""127.0.0.1:8443:443""" & vbCrLf &
               "  app:" & vbCrLf &
               "    image: example/app:latest" & vbCrLf &
               "    ports:" & vbCrLf &
               "      - ""8080:3000""" & vbCrLf &
               "      - ""53:53/udp"""
    End Function
    Public Function ParseCompose(text As String) As List(Of PortEntry)
        Dim entries As New List(Of PortEntry)()
        If String.IsNullOrWhiteSpace(text) Then Return entries
        Dim service = "" : Dim inPorts = False : Dim inServices = False
        For Each rawLine In text.Split({vbCrLf, vbLf}, StringSplitOptions.None)
            Dim line = rawLine.TrimEnd()
            If line.Trim() = "" OrElse line.TrimStart().StartsWith("#") Then Continue For
            Dim indent = line.Length - line.TrimStart().Length
            Dim trimmed = line.Trim()
            If indent = 0 Then
                inServices = (trimmed = "services:")
                inPorts = False
                Continue For
            End If
            If Not inServices Then Continue For
            If indent = 2 AndAlso trimmed.EndsWith(":") AndAlso Not trimmed.StartsWith("-") Then
                service = trimmed.Substring(0, trimmed.Length - 1).Trim()
                inPorts = False
                Continue For
            End If
            If trimmed = "ports:" Then inPorts = True : Continue For
            If inPorts AndAlso trimmed.StartsWith("-") Then
                Dim spec = trimmed.Substring(1).Trim().Trim(""""c, "'"c)
                Dim e = ParseSpec(service, spec)
                If e IsNot Nothing Then entries.Add(e)
                Continue For
            End If
            If indent <= 4 AndAlso Not trimmed.StartsWith("-") Then inPorts = False
        Next
        Return entries
    End Function
    Public Function ParseSpec(service As String, spec As String) As PortEntry
        Dim m = Regex.Match(spec, "^(?:(\d{1,3}(?:\.\d{1,3}){3}):)?(\d+)(?:-(\d+))?:(\d+)(?:-\d+)?(?:/(tcp|udp))?$", RegexOptions.IgnoreCase)
        If Not m.Success Then
            Dim singleM = Regex.Match(spec, "^(\d+)(?:/(tcp|udp))?$", RegexOptions.IgnoreCase)
            If Not singleM.Success Then Return Nothing
            Return New PortEntry With {.Service = service, .HostIp = "", .HostPort = 0, .HostPortEnd = 0,
                .ContainerPort = CInt(singleM.Groups(1).Value), .Protocol = If(singleM.Groups(2).Value = "", "tcp", singleM.Groups(2).Value.ToLowerInvariant()), .Raw = spec}
        End If
        Dim hp = CInt(m.Groups(2).Value)
        Return New PortEntry With {.Service = service, .HostIp = m.Groups(1).Value, .HostPort = hp,
            .HostPortEnd = If(m.Groups(3).Value = "", hp, CInt(m.Groups(3).Value)),
            .ContainerPort = CInt(m.Groups(4).Value),
            .Protocol = If(m.Groups(5).Value = "", "tcp", m.Groups(5).Value.ToLowerInvariant()), .Raw = spec}
    End Function
    Public Function ScopeLabel(e As PortEntry) As String
        If e.HostPort = 0 Then Return "ホスト公開なし(コンテナ内のみ)"
        If e.HostIp = "127.0.0.1" OrElse e.HostIp = "::1" Then Return "ローカルのみ(127.0.0.1)"
        If e.HostIp = "" OrElse e.HostIp = "0.0.0.0" Then Return "全インターフェース公開(LAN/外部から到達し得ます)"
        Return "指定IPのみ(" & e.HostIp & ")"
    End Function
    Public Function Diagnose(entries As List(Of PortEntry)) As List(Of String)
        Dim msgs As New List(Of String)()
        Dim seen As New Dictionary(Of String, PortEntry)()
        For Each e In entries
            If e.HostPort = 0 Then Continue For
            For p = e.HostPort To Math.Min(e.HostPortEnd, e.HostPort + 100)
                Dim key = p & "/" & e.Protocol
                If seen.ContainsKey(key) Then
                    msgs.Add("衝突: ホストポート " & key & " が「" & seen(key).Service & "」と「" & e.Service & "」で重複しています。どちらかを変更してください。")
                Else
                    seen(key) = e
                End If
            Next
            If e.HostIp = "" OrElse e.HostIp = "0.0.0.0" Then
                msgs.Add("公開範囲: 「" & e.Service & "」" & e.HostPort & "/" & e.Protocol & " は全インターフェース公開です。LAN内だけのつもりなら 127.0.0.1: を付けるか、ファイアウォール/リバースプロキシ側で制限してください。")
            End If
            If e.HostPort < 1024 Then
                msgs.Add("特権ポート: 「" & e.Service & "」" & e.HostPort & " は1024未満です。OSや他サービスと競合しやすく、権限も必要になる場合があります。")
            End If
        Next
        If msgs.Count = 0 Then msgs.Add("問題は見つかりませんでした(このCompose内の範囲)。")
        Return msgs
    End Function
    Public Function ProcessText(input As String) As String
        If String.IsNullOrWhiteSpace(input) Then Return "入力が空です。docker-compose.ymlの内容を貼り付けてください。"
        Dim entries = ParseCompose(input)
        Dim out As New List(Of String)()
        out.Add("サービス / ホスト / コンテナ / 公開範囲")
        For Each e In entries
            out.Add(e.Service & " / " & If(e.HostPort = 0, "-", e.HostPort & If(e.HostPortEnd <> e.HostPort, "-" & e.HostPortEnd, "")) & "/" & e.Protocol &
                    " / " & e.ContainerPort & " / " & ScopeLabel(e))
        Next
        out.Add("")
        out.Add("--- 診断(" & entries.Count & "件のポート定義)")
        out.AddRange(Diagnose(entries))
        out.Add("")
        out.Add("※貼り付けられたComposeの解析のみで、実際のDockerやポートへの接続・操作は行っていません。")
        Return String.Join(vbCrLf, out)
    End Function
End Module
