Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Text.Json

' Docker更新ついせき台帳 (個人利用向け追加機能, hub task 340)
' 日付付きスナップショットを保存し, 前回との差分だけを日本語で報告する読み取り専用機能.
' Dockerへの操作は一切行わない: 更新/再起動/削除/作成は行わず, 取得も docker inspect 相当の
' テキスト/JSONの解析と, ローカルファイルへのスナップショット保存だけである.
Public Class ContainerSnapshot
    Public Property Name As String = ""
    Public Property Image As String = ""
    Public Property ImageDigest As String = ""
    Public Property PublishedPorts As New List(Of String)()
    Public Property RestartCount As Integer
    Public Property State As String = ""
    Public Function PortsText() As String
        If PublishedPorts Is Nothing OrElse PublishedPorts.Count = 0 Then Return "-"
        Return String.Join(", ", PublishedPorts.OrderBy(Function(p) p))
    End Function
    Public Function ImageText() As String
        If ImageDigest = "" Then Return Image
        Return Image & " (" & ImageDigest & ")"
    End Function
End Class

Public Class DockerSnapshot
    Public Property TakenAt As DateTime
    Public Property Containers As New List(Of ContainerSnapshot)()
End Class

Public Class SnapshotDiff
    Public Property Added As New List(Of ContainerSnapshot)()
    Public Property Removed As New List(Of ContainerSnapshot)()
    Public Property ImageChanged As New List(Of String)()
    Public Property PortChanged As New List(Of String)()
    Public Property RestartSpikes As New List(Of String)()
    Public Property StateChanged As New List(Of String)()
    Public Function HasChanges() As Boolean
        Return Added.Count + Removed.Count + ImageChanged.Count + PortChanged.Count + RestartSpikes.Count + StateChanged.Count > 0
    End Function
    Public Function TotalChanges() As Integer
        Return Added.Count + Removed.Count + ImageChanged.Count + PortChanged.Count + RestartSpikes.Count + StateChanged.Count
    End Function
End Class

Public Module SnapshotLedger
    Public Const DefaultRestartSpikeThreshold As Integer = 3

    ' 貼り付け形式: 1行1コンテナ, 名前|イメージ|ダイジェスト|公開ポート(カンマ区切り)|再起動回数|状態
    ' 例: web|nginx:1.27|sha256:abc|8080:80/tcp,8443:443/tcp|0|running
    Public Function ParseSnapshotText(text As String, takenAt As DateTime) As DockerSnapshot
        Dim snap As New DockerSnapshot With {.TakenAt = takenAt}
        If String.IsNullOrWhiteSpace(text) Then Return snap
        For Each raw In text.Split({vbCrLf, vbLf}, StringSplitOptions.None)
            Dim line = raw.Trim()
            If line = "" OrElse line.StartsWith("#") Then Continue For
            Dim parts = line.Split("|"c)
            If parts.Length < 2 Then Continue For
            Dim c As New ContainerSnapshot()
            c.Name = parts(0).Trim()
            c.Image = parts(1).Trim()
            If parts.Length > 2 Then c.ImageDigest = parts(2).Trim()
            If parts.Length > 3 AndAlso parts(3).Trim() <> "" AndAlso parts(3).Trim() <> "-" Then
                For Each p In parts(3).Split(","c)
                    Dim pt = p.Trim()
                    If pt <> "" Then c.PublishedPorts.Add(pt)
                Next
            End If
            If parts.Length > 4 Then
                Dim rc As Integer
                If Integer.TryParse(parts(4).Trim(), rc) Then c.RestartCount = rc
            End If
            If parts.Length > 5 Then c.State = parts(5).Trim()
            If c.Name <> "" Then snap.Containers.Add(c)
        Next
        Return snap
    End Function

    ' docker inspect の JSON 配列を解析する (読み取り専用コマンドの出力の解析のみ).
    Public Function ParseInspectJson(json As String, takenAt As DateTime) As DockerSnapshot
        Dim snap As New DockerSnapshot With {.TakenAt = takenAt}
        If String.IsNullOrWhiteSpace(json) Then Return snap
        Using doc = JsonDocument.Parse(json)
            If doc.RootElement.ValueKind <> JsonValueKind.Array Then Return snap
            For Each el In doc.RootElement.EnumerateArray()
                Dim c As New ContainerSnapshot()
                Dim nameEl As JsonElement
                If el.TryGetProperty("Name", nameEl) Then c.Name = nameEl.GetString().TrimStart("/"c)
                Dim cfg As JsonElement
                If el.TryGetProperty("Config", cfg) Then
                    Dim imgEl As JsonElement
                    If cfg.TryGetProperty("Image", imgEl) Then c.Image = If(imgEl.GetString(), "")
                End If
                Dim imageIdEl As JsonElement
                If el.TryGetProperty("Image", imageIdEl) Then c.ImageDigest = If(imageIdEl.GetString(), "")
                Dim rcEl As JsonElement
                If el.TryGetProperty("RestartCount", rcEl) Then c.RestartCount = rcEl.GetInt32()
                Dim stateEl As JsonElement
                If el.TryGetProperty("State", stateEl) Then
                    Dim statusEl As JsonElement
                    If stateEl.TryGetProperty("Status", statusEl) Then c.State = If(statusEl.GetString(), "")
                End If
                Dim netEl As JsonElement
                If el.TryGetProperty("NetworkSettings", netEl) Then
                    Dim portsEl As JsonElement
                    If netEl.TryGetProperty("Ports", portsEl) AndAlso portsEl.ValueKind = JsonValueKind.Object Then
                        For Each prop In portsEl.EnumerateObject()
                            If prop.Value.ValueKind <> JsonValueKind.Array Then Continue For
                            For Each binding In prop.Value.EnumerateArray()
                                Dim hostIp = "" : Dim hostPort = ""
                                Dim hipEl As JsonElement : Dim hpEl As JsonElement
                                If binding.TryGetProperty("HostIp", hipEl) Then hostIp = If(hipEl.GetString(), "")
                                If binding.TryGetProperty("HostPort", hpEl) Then hostPort = If(hpEl.GetString(), "")
                                If hostPort <> "" Then c.PublishedPorts.Add(If(hostIp = "", hostPort, hostIp & ":" & hostPort) & "->" & prop.Name)
                            Next
                        Next
                    End If
                End If
                c.PublishedPorts = c.PublishedPorts.OrderBy(Function(p) p).ToList()
                If c.Name <> "" Then snap.Containers.Add(c)
            Next
        End Using
        Return snap
    End Function

    Public Function ComputeDiff(previous As DockerSnapshot, current As DockerSnapshot, Optional restartSpikeThreshold As Integer = DefaultRestartSpikeThreshold) As SnapshotDiff
        Dim diff As New SnapshotDiff()
        Dim prevMap As New Dictionary(Of String, ContainerSnapshot)(StringComparer.OrdinalIgnoreCase)
        For Each c In previous.Containers : prevMap(c.Name) = c : Next
        Dim currMap As New Dictionary(Of String, ContainerSnapshot)(StringComparer.OrdinalIgnoreCase)
        For Each c In current.Containers : currMap(c.Name) = c : Next
        For Each c In current.Containers.OrderBy(Function(x) x.Name)
            If Not prevMap.ContainsKey(c.Name) Then diff.Added.Add(c)
        Next
        For Each c In previous.Containers.OrderBy(Function(x) x.Name)
            If Not currMap.ContainsKey(c.Name) Then diff.Removed.Add(c)
        Next
        For Each c In current.Containers.OrderBy(Function(x) x.Name)
            If Not prevMap.ContainsKey(c.Name) Then Continue For
            Dim p = prevMap(c.Name)
            If p.Image <> c.Image OrElse p.ImageDigest <> c.ImageDigest Then
                diff.ImageChanged.Add(c.Name & ": " & p.ImageText() & " -> " & c.ImageText())
            End If
            Dim prevPorts = String.Join(",", p.PublishedPorts.OrderBy(Function(x) x))
            Dim currPorts = String.Join(",", c.PublishedPorts.OrderBy(Function(x) x))
            If prevPorts <> currPorts Then
                diff.PortChanged.Add(c.Name & ": " & p.PortsText() & " -> " & c.PortsText())
            End If
            Dim delta = c.RestartCount - p.RestartCount
            If delta >= restartSpikeThreshold Then
                diff.RestartSpikes.Add(c.Name & ": 再起動回数 " & p.RestartCount & " -> " & c.RestartCount & " (+" & delta & ", しきい値 " & restartSpikeThreshold & " 以上)")
            End If
            If p.State <> c.State Then
                diff.StateChanged.Add(c.Name & ": " & If(p.State = "", "-", p.State) & " -> " & If(c.State = "", "-", c.State))
            End If
        Next
        Return diff
    End Function

    Public Function BuildReport(previous As DockerSnapshot, current As DockerSnapshot, diff As SnapshotDiff) As String
        Dim lines As New List(Of String)()
        lines.Add("Docker更新ついせき台帳 差分レポート")
        lines.Add("前回: " & previous.TakenAt.ToString("yyyy-MM-dd HH:mm:ss") & " (" & previous.Containers.Count & "件)")
        lines.Add("今回: " & current.TakenAt.ToString("yyyy-MM-dd HH:mm:ss") & " (" & current.Containers.Count & "件)")
        lines.Add("")
        If Not diff.HasChanges() Then
            lines.Add("前回から変更はありません。")
            lines.Add("")
            lines.Add("※この台帳は読み取り専用です。コンテナの更新・再起動・削除は行っていません。")
            Return String.Join(vbCrLf, lines)
        End If
        lines.Add("変更は " & diff.TotalChanges() & " 件です。変更があったものだけを表示します。")
        If diff.ImageChanged.Count > 0 Then
            lines.Add("")
            lines.Add("--- イメージが変わったコンテナ (" & diff.ImageChanged.Count & "件)")
            lines.AddRange(diff.ImageChanged)
        End If
        If diff.Added.Count > 0 Then
            lines.Add("")
            lines.Add("--- 追加されたコンテナ (" & diff.Added.Count & "件)")
            For Each c In diff.Added : lines.Add(c.Name & ": " & c.ImageText() & " / ポート " & c.PortsText() & " / " & c.State) : Next
        End If
        If diff.Removed.Count > 0 Then
            lines.Add("")
            lines.Add("--- 消えたコンテナ (" & diff.Removed.Count & "件)")
            For Each c In diff.Removed : lines.Add(c.Name & ": " & c.ImageText() & " / ポート " & c.PortsText() & " / " & c.State) : Next
        End If
        If diff.PortChanged.Count > 0 Then
            lines.Add("")
            lines.Add("--- 公開ポートが変わったコンテナ (" & diff.PortChanged.Count & "件)")
            lines.AddRange(diff.PortChanged)
        End If
        If diff.RestartSpikes.Count > 0 Then
            lines.Add("")
            lines.Add("--- 再起動回数が急増したコンテナ (" & diff.RestartSpikes.Count & "件)")
            lines.AddRange(diff.RestartSpikes)
        End If
        If diff.StateChanged.Count > 0 Then
            lines.Add("")
            lines.Add("--- 状態が変わったコンテナ (" & diff.StateChanged.Count & "件)")
            lines.AddRange(diff.StateChanged)
        End If
        lines.Add("")
        lines.Add("※この台帳は読み取り専用です。コンテナの更新・再起動・削除は行っていません。")
        Return String.Join(vbCrLf, lines)
    End Function

    Public Function DefaultSnapshotDirectory() As String
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DockerPortTenkenKoubou", "snapshots")
    End Function

    ' スナップショットを日付付きファイルに保存する. 既存ファイルは上書きしない.
    Public Function SaveSnapshot(dir As String, snap As DockerSnapshot) As String
        Directory.CreateDirectory(dir)
        Dim baseName = "snapshot-" & snap.TakenAt.ToString("yyyyMMdd-HHmmss")
        Dim filePath As String = IO.Path.Combine(dir, baseName & ".json")
        Dim n = 2
        While File.Exists(filePath)
            filePath = IO.Path.Combine(dir, baseName & "-" & n & ".json")
            n += 1
        End While
        Dim options As New JsonSerializerOptions With {.WriteIndented = True}
        File.WriteAllText(filePath, JsonSerializer.Serialize(snap, options), New UTF8Encoding(False))
        Return filePath
    End Function

    Public Function LoadSnapshot(path As String) As DockerSnapshot
        Dim json = File.ReadAllText(path, Encoding.UTF8)
        Dim snap = JsonSerializer.Deserialize(Of DockerSnapshot)(json)
        If snap Is Nothing Then Return New DockerSnapshot()
        If snap.Containers Is Nothing Then snap.Containers = New List(Of ContainerSnapshot)()
        For Each c In snap.Containers
            If c.PublishedPorts Is Nothing Then c.PublishedPorts = New List(Of String)()
        Next
        Return snap
    End Function

    Public Function ListSnapshotFiles(dir As String) As List(Of String)
        Dim files As New List(Of String)()
        If Not Directory.Exists(dir) Then Return files
        files.AddRange(Directory.GetFiles(dir, "snapshot-*.json"))
        files.Sort()
        Return files
    End Function

    Public Function SamplePreviousText() As String
        Return "# 名前|イメージ|ダイジェスト|公開ポート|再起動回数|状態" & vbCrLf &
               "web|nginx:1.26|sha256:aaa111|8080:80/tcp|0|running" & vbCrLf &
               "db|postgres:16|sha256:bbb222|5432:5432/tcp|1|running" & vbCrLf &
               "old-worker|example/worker:1.0|sha256:ccc333||0|running" & vbCrLf &
               "cache|redis:7|sha256:ddd444|6379:6379/tcp|0|running"
    End Function

    Public Function SampleCurrentText() As String
        Return "# 名前|イメージ|ダイジェスト|公開ポート|再起動回数|状態" & vbCrLf &
               "web|nginx:1.27|sha256:eee555|8080:80/tcp|0|running" & vbCrLf &
               "db|postgres:16|sha256:bbb222|15432:5432/tcp|6|running" & vbCrLf &
               "cache|redis:7|sha256:ddd444|6379:6379/tcp|0|running" & vbCrLf &
               "new-api|example/api:2.0|sha256:fff666|9000:9000/tcp|0|running"
    End Function

    Public Function SampleInspectJson() As String
        Return "[{""Name"":""/web"",""Config"":{""Image"":""nginx:1.27""},""Image"":""sha256:eee555"",""RestartCount"":2,""State"":{""Status"":""running""},""NetworkSettings"":{""Ports"":{""80/tcp"":[{""HostIp"":"""",""HostPort"":""8080""}]}}}]"
    End Function
End Module
