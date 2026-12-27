Imports System
Imports System.Diagnostics
Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

' Docker更新ついせき台帳フォーム (hub task 340, 個人利用向け)
' 貼り付けた docker inspect JSON / 台帳形式テキストをスナップショットとして保存し,
' 直前のスナップショットとの差分だけを日本語で表示する. Dockerの更新・再起動は行わない.
Public Class SnapshotLedgerForm
    Inherits Form
    Private ReadOnly _input As New TextBox()
    Private ReadOnly _output As New TextBox()
    Private ReadOnly _status As New Label()

    Public Sub New()
        Text = "Docker更新ついせき台帳 (読み取り専用)"
        Width = 1100 : Height = 760
        MinimumSize = New Size(860, 560)
        StartPosition = FormStartPosition.CenterScreen
        Font = New Font("Yu Gothic UI", 9.5F)
        Dim note As New Label With {.Text = "スナップショット保存先: " & SnapshotLedger.DefaultSnapshotDirectory() & " / 取得は読み取り専用で, コンテナの更新・再起動・削除は行いません。入力形式: docker inspect のJSON, または 名前|イメージ|ダイジェスト|公開ポート|再起動回数|状態", .Dock = DockStyle.Top, .Height = 44, .Padding = New Padding(8, 6, 8, 0)}
        Dim toolbar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .Height = 44, .Padding = New Padding(6)}
        Dim saveButton As New Button With {.Text = "保存して差分表示", .Width = 150, .Height = 32}
        AddHandler saveButton.Click, Sub(s, e) SaveAndDiff()
        Dim diffButton As New Button With {.Text = "保存せず差分だけ", .Width = 140, .Height = 32}
        AddHandler diffButton.Click, Sub(s, e) DiffOnly()
        Dim fetchButton As New Button With {.Text = "Dockerから取得(inspectのみ)", .Width = 190, .Height = 32}
        AddHandler fetchButton.Click, Sub(s, e) FetchFromDocker()
        Dim sampleButton As New Button With {.Text = "サンプル差分", .Width = 120, .Height = 32}
        AddHandler sampleButton.Click, Sub(s, e) LoadSampleDiff()
        Dim copyButton As New Button With {.Text = "結果をコピー", .Width = 130, .Height = 32}
        AddHandler copyButton.Click, Sub(s, e)
                                         If _output.Text <> "" Then Clipboard.SetText(_output.Text)
                                         _status.Text = "結果をコピーしました。"
                                     End Sub
        toolbar.Controls.AddRange({saveButton, diffButton, fetchButton, sampleButton, copyButton})
        _status.Dock = DockStyle.Bottom : _status.Height = 28 : _status.Padding = New Padding(8, 4, 8, 0)
        _status.Text = "docker inspect のJSONか台帳形式テキストを貼り付けてください。外部送信は行いません。"
        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Vertical}
        Dim leftPanel As New Panel With {.Dock = DockStyle.Fill}
        Dim leftLabel As New Label With {.Text = "現在のコンテナ一覧 (inspect JSON / 台帳形式)", .Dock = DockStyle.Top, .Height = 24}
        _input.Dock = DockStyle.Fill : _input.Multiline = True : _input.AcceptsTab = True
        _input.ScrollBars = ScrollBars.Both : _input.WordWrap = False : _input.Font = New Font("Consolas", 10.0F)
        leftPanel.Controls.Add(_input) : leftPanel.Controls.Add(leftLabel)
        Dim rightPanel As New Panel With {.Dock = DockStyle.Fill}
        Dim rightLabel As New Label With {.Text = "差分レポート (変更があったものだけ)", .Dock = DockStyle.Top, .Height = 24}
        _output.Dock = DockStyle.Fill : _output.Multiline = True : _output.ReadOnly = True
        _output.ScrollBars = ScrollBars.Both : _output.WordWrap = False : _output.Font = New Font("Consolas", 10.0F)
        rightPanel.Controls.Add(_output) : rightPanel.Controls.Add(rightLabel)
        split.Panel1.Controls.Add(leftPanel) : split.Panel2.Controls.Add(rightPanel)
        Controls.Add(split) : Controls.Add(_status) : Controls.Add(toolbar) : Controls.Add(note)
        AddHandler Shown, Sub(s, e) split.SplitterDistance = CInt(Width * 0.48)
    End Sub

    Private Function ParseInput() As DockerSnapshot
        Dim text = _input.Text.Trim()
        If text.StartsWith("[") Then Return SnapshotLedger.ParseInspectJson(text, DateTime.Now)
        Return SnapshotLedger.ParseSnapshotText(text, DateTime.Now)
    End Function

    Private Function PreviousSnapshot() As DockerSnapshot
        Dim files = SnapshotLedger.ListSnapshotFiles(SnapshotLedger.DefaultSnapshotDirectory())
        If files.Count = 0 Then Return Nothing
        Return SnapshotLedger.LoadSnapshot(files(files.Count - 1))
    End Function

    Private Sub SaveAndDiff()
        Try
            Dim current = ParseInput()
            If current.Containers.Count = 0 Then _output.Text = "コンテナを1件も読み取れませんでした。形式を確認してください。" : Return
            Dim prev = PreviousSnapshot()
            Dim saved = SnapshotLedger.SaveSnapshot(SnapshotLedger.DefaultSnapshotDirectory(), current)
            If prev Is Nothing Then
                _output.Text = "最初のスナップショットを保存しました: " & saved & vbCrLf & "次回から前回との差分が表示されます。(" & current.Containers.Count & "件)"
            Else
                _output.Text = SnapshotLedger.BuildReport(prev, current, SnapshotLedger.ComputeDiff(prev, current)) & vbCrLf & vbCrLf & "保存先: " & saved
            End If
            _status.Text = "完了しました。Dockerへの操作は行っていません。"
        Catch ex As Exception
            _output.Text = "エラー: " & ex.Message : _status.Text = "エラーが発生しました。"
        End Try
    End Sub

    Private Sub DiffOnly()
        Try
            Dim current = ParseInput()
            Dim prev = PreviousSnapshot()
            If prev Is Nothing Then _output.Text = "保存済みスナップショットがありません。まず「保存して差分表示」で1件保存してください。" : Return
            _output.Text = SnapshotLedger.BuildReport(prev, current, SnapshotLedger.ComputeDiff(prev, current))
            _status.Text = "差分を表示しました (保存はしていません)。"
        Catch ex As Exception
            _output.Text = "エラー: " & ex.Message : _status.Text = "エラーが発生しました。"
        End Try
    End Sub

    ' 読み取り専用コマンドだけを実行する: docker ps -aq でID一覧, docker inspect で詳細取得.
    Private Sub FetchFromDocker()
        Try
            Dim ids = RunReadOnly("docker", "ps -aq")
            If ids.Trim() = "" Then _output.Text = "コンテナが見つかりませんでした (docker ps -aq が空です)。" : Return
            Dim idArgs = String.Join(" ", ids.Split({vbCrLf, vbLf, " "c}, StringSplitOptions.RemoveEmptyEntries))
            _input.Text = RunReadOnly("docker", "inspect " & idArgs)
            _status.Text = "docker inspect の結果を取り込みました。内容を確認して「保存して差分表示」を押してください。"
        Catch ex As Exception
            _output.Text = "Dockerから取得できませんでした: " & ex.Message & vbCrLf & "docker inspect の出力を手で貼り付ける方法でも使えます。"
            _status.Text = "取得に失敗しました。"
        End Try
    End Sub

    Private Function RunReadOnly(fileName As String, arguments As String) As String
        Dim psi As New ProcessStartInfo(fileName, arguments) With {.RedirectStandardOutput = True, .RedirectStandardError = True, .UseShellExecute = False, .CreateNoWindow = True}
        Using p = Process.Start(psi)
            Dim output = p.StandardOutput.ReadToEnd()
            p.WaitForExit(30000)
            If p.ExitCode <> 0 Then Throw New InvalidOperationException(p.StandardError.ReadToEnd())
            Return output
        End Using
    End Function

    Public Sub LoadSampleDiff()
        Dim prev = SnapshotLedger.ParseSnapshotText(SnapshotLedger.SamplePreviousText(), DateTime.Now.AddDays(-1))
        Dim curr = SnapshotLedger.ParseSnapshotText(SnapshotLedger.SampleCurrentText(), DateTime.Now)
        _input.Text = SnapshotLedger.SampleCurrentText()
        _output.Text = SnapshotLedger.BuildReport(prev, curr, SnapshotLedger.ComputeDiff(prev, curr))
        _status.Text = "サンプル差分を表示しました。"
    End Sub
End Class
