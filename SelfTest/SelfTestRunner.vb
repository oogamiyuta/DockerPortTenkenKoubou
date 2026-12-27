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

            ' --- Docker更新ついせき台帳 (hub task 340) ---
            Dim prevSnap = SnapshotLedger.ParseSnapshotText(SnapshotLedger.SamplePreviousText(), New DateTime(2026, 12, 26, 10, 0, 0))
            Dim currSnap = SnapshotLedger.ParseSnapshotText(SnapshotLedger.SampleCurrentText(), New DateTime(2026, 12, 27, 10, 0, 0))
            Check("台帳: 前回を4件解析", prevSnap.Containers.Count = 4, prevSnap.Containers.Count & "件")
            Check("台帳: 今回を4件解析", currSnap.Containers.Count = 4, currSnap.Containers.Count & "件")
            Dim diff = SnapshotLedger.ComputeDiff(prevSnap, currSnap)
            Check("台帳: イメージ変更はwebの1件", diff.ImageChanged.Count = 1 AndAlso diff.ImageChanged(0).Contains("web"), String.Join(";", diff.ImageChanged))
            Check("台帳: 追加はnew-apiの1件", diff.Added.Count = 1 AndAlso diff.Added(0).Name = "new-api", "")
            Check("台帳: 削除はold-workerの1件", diff.Removed.Count = 1 AndAlso diff.Removed(0).Name = "old-worker", "")
            Check("台帳: ポート変更はdbの1件", diff.PortChanged.Count = 1 AndAlso diff.PortChanged(0).Contains("db"), String.Join(";", diff.PortChanged))
            Check("台帳: 再起動急増はdbの1件(+5)", diff.RestartSpikes.Count = 1 AndAlso diff.RestartSpikes(0).Contains("db"), String.Join(";", diff.RestartSpikes))
            Check("台帳: 変更なしのcacheは差分に出ない", Not String.Join(";", diff.ImageChanged).Contains("cache") AndAlso Not String.Join(";", diff.PortChanged).Contains("cache"), "")
            Dim report = SnapshotLedger.BuildReport(prevSnap, currSnap, diff)
            Check("台帳: レポートに変更5件", report.Contains("変更は 5 件"), report.Split({vbCrLf}, StringSplitOptions.None)(3))
            Check("台帳: レポートは読み取り専用を明記", report.Contains("読み取り専用") AndAlso report.Contains("再起動・削除は行っていません"), "")
            Dim sameDiff = SnapshotLedger.ComputeDiff(prevSnap, prevSnap)
            Check("台帳: 同一スナップショットは差分なし", Not sameDiff.HasChanges(), "")
            Check("台帳: 差分なしレポート文言", SnapshotLedger.BuildReport(prevSnap, prevSnap, sameDiff).Contains("変更はありません"), "")
            Dim smallSpike = SnapshotLedger.ComputeDiff(prevSnap, SnapshotLedger.ParseSnapshotText(SnapshotLedger.SamplePreviousText().Replace("|1|running", "|3|running"), New DateTime(2026, 12, 27, 10, 0, 0)))
            Check("台帳: 再起動+2は急増にしない(しきい値3)", smallSpike.RestartSpikes.Count = 0, "")
            Dim inspectSnap = SnapshotLedger.ParseInspectJson(SnapshotLedger.SampleInspectJson(), New DateTime(2026, 12, 27, 10, 0, 0))
            Check("台帳: inspect JSONを1件解析", inspectSnap.Containers.Count = 1 AndAlso inspectSnap.Containers(0).Name = "web", "")
            Check("台帳: inspectのポート/再起動/状態", inspectSnap.Containers(0).PublishedPorts.Count = 1 AndAlso inspectSnap.Containers(0).RestartCount = 2 AndAlso inspectSnap.Containers(0).State = "running", "")
            Dim tmpDir = Path.Combine(outDir, "ledger-test")
            Dim savedPath = SnapshotLedger.SaveSnapshot(tmpDir, prevSnap)
            Dim savedPath2 = SnapshotLedger.SaveSnapshot(tmpDir, prevSnap)
            Check("台帳: 保存は上書きしない", savedPath <> savedPath2 AndAlso File.Exists(savedPath) AndAlso File.Exists(savedPath2), "")
            Dim loaded = SnapshotLedger.LoadSnapshot(savedPath)
            Check("台帳: 保存と読込が一致", loaded.Containers.Count = 4 AndAlso loaded.Containers(0).Name = "web" AndAlso loaded.Containers(1).RestartCount = 1, "")
            Check("台帳: 一覧は2件", SnapshotLedger.ListSnapshotFiles(tmpDir).Count = 2, "")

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
