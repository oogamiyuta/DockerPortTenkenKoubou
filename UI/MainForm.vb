Imports System
Imports System.Drawing
Imports System.Windows.Forms
Public Class MainForm
    Inherits Form
    Private ReadOnly _input As New TextBox()
    Private ReadOnly _output As New TextBox()
    Private ReadOnly _status As New Label()
    Public Sub New()
        Text = "Docker公開ポート点検工房(無料版)"
        Width = 1100 : Height = 760
        MinimumSize = New Size(860, 560)
        StartPosition = FormStartPosition.CenterScreen
        Font = New Font("Yu Gothic UI", 9.5F)
        Dim note As New Label With {.Text = "Composeのportsを解析し、衝突・公開範囲(全公開/ローカルのみ)・特権ポートを日本語で診断します。実際のDocker操作は行いません。", .Dock = DockStyle.Top, .Height = 40, .Padding = New Padding(8, 6, 8, 0)}
        Dim toolbar As New FlowLayoutPanel With {.Dock = DockStyle.Top, .Height = 44, .Padding = New Padding(6)}
        Dim runButton As New Button With {.Text = "実行する", .Width = 120, .Height = 32}
        AddHandler runButton.Click, Sub(s, e) RunProcess()
        Dim sampleButton As New Button With {.Text = "サンプル入力", .Width = 120, .Height = 32}
        AddHandler sampleButton.Click, Sub(s, e)
                                           _input.Text = CoreEngine.SampleText()
                                           RunProcess()
                                       End Sub
        Dim copyButton As New Button With {.Text = "結果をコピー", .Width = 130, .Height = 32}
        AddHandler copyButton.Click, Sub(s, e)
                                         If _output.Text <> "" Then Clipboard.SetText(_output.Text)
                                         _status.Text = "結果をコピーしました。内容を確認してから使ってください。"
                                     End Sub
        Dim clearButton As New Button With {.Text = "クリア", .Width = 90, .Height = 32}
        AddHandler clearButton.Click, Sub(s, e)
                                          _input.Clear() : _output.Clear()
                                          _status.Text = "入力して「実行する」を押してください。"
                                      End Sub
        Dim ledgerButton As New Button With {.Text = "更新ついせき台帳", .Width = 140, .Height = 32}
        AddHandler ledgerButton.Click, Sub(s, e)
                                           Using ledgerForm As New SnapshotLedgerForm()
                                               ledgerForm.ShowDialog(Me)
                                           End Using
                                       End Sub
        toolbar.Controls.AddRange({runButton, sampleButton, copyButton, clearButton, ledgerButton})
        _status.Dock = DockStyle.Bottom : _status.Height = 28
        _status.Padding = New Padding(8, 4, 8, 0)
        _status.Text = "入力して「実行する」を押してください。外部送信は行いません。"
        Dim split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Vertical}
        Dim leftPanel As New Panel With {.Dock = DockStyle.Fill}
        Dim leftLabel As New Label With {.Text = "docker-compose.ymlの内容を貼り付け(有料版は ---待ち受け--- の後にnetstat/ss結果)", .Dock = DockStyle.Top, .Height = 24}
        _input.Dock = DockStyle.Fill : _input.Multiline = True : _input.AcceptsTab = True
        _input.ScrollBars = ScrollBars.Both : _input.WordWrap = False
        _input.Font = New Font("Consolas", 10.0F)
        leftPanel.Controls.Add(_input) : leftPanel.Controls.Add(leftLabel)
        Dim rightPanel As New Panel With {.Dock = DockStyle.Fill}
        Dim rightLabel As New Label With {.Text = "結果プレビュー(元データは変更しません)", .Dock = DockStyle.Top, .Height = 24}
        _output.Dock = DockStyle.Fill : _output.Multiline = True : _output.ReadOnly = True
        _output.ScrollBars = ScrollBars.Both : _output.WordWrap = False
        _output.Font = New Font("Consolas", 10.0F)
        rightPanel.Controls.Add(_output) : rightPanel.Controls.Add(rightLabel)
        split.Panel1.Controls.Add(leftPanel) : split.Panel2.Controls.Add(rightPanel)
        Controls.Add(split) : Controls.Add(_status) : Controls.Add(toolbar) : Controls.Add(note)
        AddHandler Shown, Sub(s, e) split.SplitterDistance = CInt(Width * 0.48)
    End Sub
    Public Sub LoadDemo()
        _input.Text = CoreEngine.SampleText()
        RunProcess()
    End Sub
    Private Sub RunProcess()
        Try
            _output.Text = CoreEngine.ProcessText(_input.Text)
            _status.Text = "完了しました。プレビューを確認してください。元データは変更していません。"
        Catch ex As Exception
            _output.Text = "エラー: " & ex.Message
            _status.Text = "エラーが発生しました。"
        End Try
    End Sub
End Class
