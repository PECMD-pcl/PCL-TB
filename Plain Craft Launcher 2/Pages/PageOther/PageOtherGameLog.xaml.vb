Imports System.IO
Imports System.Windows.Documents
Imports System.Windows.Threading
Imports Microsoft.Win32

''' <summary>
''' 游戏实时日志页：列出运行中的 Minecraft 进程，实时显示日志并可导出。
''' 移植自 PCL CE 2.15.1 的 PageLogLeft/PageLogRight，底层复用 PCL TB 的 ModWatcher。
''' </summary>
Public Class PageOtherGameLog
    Implements IRefreshable

    Private CurrentWatcher As ModWatcher.Watcher = Nothing
    Private ReadOnly LogTimer As New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(500)}
    Private LastLogCount As Integer = -1
    Private IsLoadedOnce As Boolean = False
    Private ReadOnly MaxLines As Integer = 500

#Region "加载"

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        AddHandler LogTimer.Tick, AddressOf LogTimer_Tick
        LogTimer.Start()
        RefreshList()
        IsLoadedOnce = True
    End Sub

    Private Sub Page_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        LogTimer.Stop()
        RemoveHandler LogTimer.Tick, AddressOf LogTimer_Tick
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If Not IsLoadedOnce Then Return
        RefreshList()
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        RefreshList()
    End Sub

    ''' <summary>刷新运行中的游戏进程列表。</summary>
    Private Sub RefreshList()
        PanProcesses.Children.Clear()
        Dim Watchers As New List(Of ModWatcher.Watcher)
        SyncLock ModWatcher.McWatcherList
            For Each W In ModWatcher.McWatcherList
                If W.GameProcess IsNot Nothing AndAlso Not W.GameProcess.HasExited Then Watchers.Add(W)
            Next
        End SyncLock

        If Watchers.Count = 0 Then
            PanProcesses.Children.Add(New TextBlock With {
                .Text = "当前没有运行中的游戏。启动一个游戏后，这里会显示它的实时日志。",
                .FontSize = 12, .Foreground = New SolidColorBrush(New MyColor("#909090"))
            })
            SelectWatcher(Nothing)
            Return
        End If

        For Each W In Watchers
            Dim Pid = If(W.GameProcess Is Nothing, 0, W.GameProcess.Id)
            Dim InstanceName = If(W.Instance Is Nothing, "未知版本", W.Instance.Name)
            Dim Card As New Border With {
                .Margin = New Thickness(0, 0, 0, 8), .CornerRadius = New CornerRadius(4),
                .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
                .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")),
                .Padding = New Thickness(12, 8, 8, 8), .Cursor = Cursors.Hand, .Tag = W
            }
            Dim G As New Grid
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim Left As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
            Left.Children.Add(New TextBlock With {.Text = $"{InstanceName}　(PID {Pid})", .FontSize = 13,
                .FontWeight = FontWeights.Bold, .Foreground = New SolidColorBrush(New MyColor("#303030"))})
            Left.Children.Add(New TextBlock With {.Text = "状态：" & W.State.ToString, .FontSize = 11,
                .Foreground = New SolidColorBrush(New MyColor("#909090")), .Margin = New Thickness(0, 2, 0, 0)})
            Grid.SetColumn(Left, 0)
            G.Children.Add(Left)
            Dim Sel As New TextBlock With {.Text = If(W Is CurrentWatcher, "已选中", "点击选择"), .FontSize = 11,
                .VerticalAlignment = VerticalAlignment.Center,
                .Foreground = New SolidColorBrush(New MyColor("#2D7DE0"))}
            Grid.SetColumn(Sel, 1)
            G.Children.Add(Sel)
            Card.Child = G
            AddHandler Card.MouseLeftButtonUp, Sub(sender, e) SelectWatcher(W)
            PanProcesses.Children.Add(Card)
        Next

        '若当前选中的进程已退出，自动选第一个
        If CurrentWatcher Is Nothing OrElse CurrentWatcher.GameProcess Is Nothing OrElse CurrentWatcher.GameProcess.HasExited Then
            SelectWatcher(Watchers(0))
        End If
    End Sub

    Private Sub SelectWatcher(W As ModWatcher.Watcher)
        CurrentWatcher = W
        LastLogCount = -1
        RtLog.Document.Blocks.Clear()
        If W Is Nothing Then
            LabStats.Text = "未选择游戏进程"
            Return
        End If
        LabStats.Text = $"PID {If(W.GameProcess, Nothing)?.Id}　|　共 {W.LatestLog.Count} 行日志（最多保留 {MaxLines} 行）"
        AppendAllLogs()
    End Sub

#End Region

#Region "实时日志"

    Private Sub LogTimer_Tick(sender As Object, e As EventArgs)
        If CurrentWatcher Is Nothing Then Return
        If CurrentWatcher.GameProcess IsNot Nothing AndAlso CurrentWatcher.GameProcess.HasExited Then
            RefreshList()
            Return
        End If
        '增量追加新日志（LatestLog 是 ConcurrentQueue，超过上限会出队，用计数差判断）
        Dim Cnt = CurrentWatcher.LatestLog.Count
        If LastLogCount < 0 Then LastLogCount = 0
        If Cnt <> LastLogCount Then
            If Cnt < LastLogCount Then
                '日志被截断（出队），全量重绘
                AppendAllLogs()
            Else
                Dim All = CurrentWatcher.LatestLog.ToArray()
                For i = LastLogCount To Cnt - 1
                    If i < All.Length Then AppendLogLine(All(i))
                Next
            End If
            LastLogCount = Cnt
            LabStats.Text = $"PID {If(CurrentWatcher.GameProcess, Nothing)?.Id}　|　共 {Cnt} 行日志（最多保留 {MaxLines} 行）"
            If CheckAutoScroll.IsChecked Then
                RtLog.ScrollToEnd()
            End If
        End If
    End Sub

    Private Sub AppendAllLogs()
        RtLog.Document.Blocks.Clear()
        If CurrentWatcher Is Nothing Then Return
        For Each Line In CurrentWatcher.LatestLog.ToArray()
            AppendLogLine(Line)
        Next
        LastLogCount = CurrentWatcher.LatestLog.Count
    End Sub

    ''' <summary>按日志级别着色追加一行。</summary>
    Private Sub AppendLogLine(Text As String)
        If Text Is Nothing Then Return
        Dim Color As Color = New MyColor("#424242")
        Dim Lower = Text.ToLowerInvariant()
        If Lower.Contains("/error") OrElse Lower.Contains("[error]") OrElse Lower.Contains("exception") OrElse Lower.Contains("crash") Then
            Color = New MyColor("#B71C1C")
        ElseIf Lower.Contains("/warn") OrElse Lower.Contains("[warn") Then
            Color = New MyColor("#E65100")
        ElseIf Lower.Contains("/fatal") OrElse Lower.Contains("[fatal") Then
            Color = New MyColor("#880E4F")
        ElseIf Lower.Contains("/debug") OrElse Lower.Contains("[debug") Then
            Color = New MyColor("#909090")
        End If
        Dim Para As New Paragraph With {.Margin = New Thickness(0, 0, 0, 1)}
        Para.Inlines.Add(New Run(Text) With {.Foreground = New SolidColorBrush(Color)})
        RtLog.Document.Blocks.Add(Para)
        '行数上限，移除最旧
        While RtLog.Document.Blocks.Count > MaxLines
            RtLog.Document.Blocks.Remove(RtLog.Document.Blocks.FirstBlock)
        End While
    End Sub

#End Region

#Region "操作"

    Private Sub BtnExport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnExport.Click
        If CurrentWatcher Is Nothing Then Hint("请先选择一个游戏进程", HintType.Yellow) : Return
        Try
            Dim Dlg As New SaveFileDialog With {
                .Title = "导出游戏日志", .Filter = "文本文件 (*.log)|*.log|所有文件 (*.*)|*.*",
                .FileName = $"gamelog_{If(CurrentWatcher.GameProcess, Nothing)?.Id}_{DateTime.Now:yyyyMMdd_HHmmss}.log"
            }
            If Dlg.ShowDialog() <> True Then Return
            File.WriteAllLines(Dlg.FileName, CurrentWatcher.LatestLog.ToArray())
            Hint("日志已导出", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[GameLog] 导出日志失败")
            Hint("导出失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnJstack_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnJstack.Click
        If CurrentWatcher Is Nothing Then Hint("请先选择一个游戏进程", HintType.Yellow) : Return
        Try
            Dim Pid = CurrentWatcher.GameProcess.Id
            Dim Dlg As New SaveFileDialog With {
                .Title = "导出线程栈", .Filter = "文本文件 (*.txt)|*.txt",
                .FileName = $"jstack_{Pid}_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            }
            If Dlg.ShowDialog() <> True Then Return
            '用 jcmd 获取线程栈（从游戏进程路径推出 Java 目录）
            Dim JavaExe = ""
            Try
                If CurrentWatcher.GameProcess IsNot Nothing Then JavaExe = CurrentWatcher.GameProcess.MainModule.FileName
            Catch
            End Try
            If String.IsNullOrEmpty(JavaExe) OrElse Not File.Exists(JavaExe) Then
                Hint("无法确定该游戏使用的 Java 路径", HintType.Red) : Return
            End If
            Dim Jcmd = IO.Path.Combine(IO.Path.GetDirectoryName(JavaExe), "jcmd.exe")
            If Not File.Exists(Jcmd) Then
                Hint("Java 目录下没有 jcmd.exe，无法导出线程栈", HintType.Red) : Return
            End If
            Dim Result = RunProcessCapture(Jcmd, $"{Pid} Thread.print")
            File.WriteAllText(Dlg.FileName, Result)
            Hint("线程栈已导出", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[GameLog] 导出线程栈失败")
            Hint("导出失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnKill_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnKill.Click
        If CurrentWatcher Is Nothing Then Hint("请先选择一个游戏进程", HintType.Yellow) : Return
        If MyMsgBox("确定要强制结束这个游戏进程吗？未保存的进度会丢失。", "结束游戏", "结束", "取消") <> 1 Then Return
        Try
            CurrentWatcher.GameProcess.Kill()
            Hint("已结束游戏进程", HintType.Green)
            RefreshList()
        Catch ex As Exception
            Hint("结束进程失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>运行外部程序并捕获输出。</summary>
    Private Function RunProcessCapture(Exe As String, Args As String) As String
        Dim Si As New ProcessStartInfo With {
            .FileName = Exe, .Arguments = Args, .UseShellExecute = False,
            .RedirectStandardOutput = True, .RedirectStandardError = True, .CreateNoWindow = True
        }
        Using P = Process.Start(Si)
            Dim Out = P.StandardOutput.ReadToEnd()
            Dim Err = P.StandardError.ReadToEnd()
            P.WaitForExit(10000)
            Return Out & vbCrLf & Err
        End Using
    End Function

#End Region

End Class
