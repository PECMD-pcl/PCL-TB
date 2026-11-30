Imports Newtonsoft.Json.Linq
Imports System.Net

''' <summary>
''' 【PCL TB】反馈页：拉取 PECMD-pcl/PCL-TB 的 GitHub Issues，按状态分组展示。
''' 对齐 PCL CE 的反馈页布局。
''' </summary>
Public Class PageOtherFeedback

    Private Const IssueRepo As String = "PECMD-pcl/PCL-TB"
    Private Const IssueApi As String = "https://api.github.com/repos/" & IssueRepo & "/issues?state=all&per_page=30&sort=updated&direction=desc"
    Private ReadOnly Mirrors As String() = {"https://ghfast.top/", "https://gh-proxy.com/", "https://ghproxy.net/"}
    Private LoadedOnce As Boolean = False

    Private IssueClass As New Dictionary(Of Integer, JObject)

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If LoadedOnce Then Return
        LoadedOnce = True
        LoadIssues()
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As EventArgs) Handles BtnRefresh.Click
        ModFeedback.ResetCache()
        LoadIssues()
    End Sub

    Private Sub BtnSubmit_Click(sender As Object, e As EventArgs) Handles BtnSubmit.Click
        If Not ModFeedback.IssuesEnabled() Then
            If MyMsgBox("PCL TB 仓库尚未启用 GitHub Issues，无法提交反馈。" & vbCrLf &
                        "请在 GitHub 仓库设置中开启：Settings → General → Features → Issues。" & vbCrLf &
                        "是否现在打开设置页面？", "无法提交反馈", "打开设置", "取消") = 1 Then
                OpenWebsite($"https://github.com/{IssueRepo}/settings")
            End If
            Return
        End If
        OpenWebsite($"https://github.com/{IssueRepo}/issues/new")
    End Sub

    Private Sub LoadIssues()
        If Not ModFeedback.IssuesEnabled() Then
            Hint("PCL TB 仓库未启用 GitHub Issues，请在仓库设置中开启。", HintType.Blue)
            PanProcessing.Children.Clear()
            PanWaiting.Children.Clear()
            PanFinished.Children.Clear()
            Dim Tip As New TextBlock With {
                .Text = "PCL TB 仓库尚未启用 GitHub Issues，因此无法显示反馈列表。" & vbCrLf &
                        "请在 GitHub 仓库设置中开启：Settings → General → Features → Issues。" & vbCrLf &
                        "开启后点击「刷新列表」即可加载。",
                .FontSize = 13, .TextWrapping = TextWrapping.Wrap, .Opacity = 0.75, .Margin = New Thickness(0, 8, 0, 8)}
            PanWaiting.Children.Add(Tip)
            Return
        End If
        PanProcessing.Children.Clear()
        PanWaiting.Children.Clear()
        PanFinished.Children.Clear()
        Hint("正在获取反馈列表……", Log:=False)
        RunInNewThread(
        Sub()
            Dim Raw As String = Nothing
            For Each Prefix As String In (New String() {""}).Concat(Mirrors)
                Try
                    Dim Req As HttpWebRequest = CType(WebRequest.Create(Prefix & IssueApi), HttpWebRequest)
                    Req.UserAgent = "PCLTB-Feedback"
                    Req.Timeout = 8000
                    Req.ReadWriteTimeout = 8000
                    Req.AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate
                    Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
                        Using Reader As New IO.StreamReader(Resp.GetResponseStream(), Text.Encoding.UTF8)
                            Raw = Reader.ReadToEnd()
                        End Using
                    End Using
                    If Raw IsNot Nothing Then Exit For
                Catch ex As Exception
                    Logger.Info($"[Feedback] {If(Prefix = "", "直连", Prefix)}获取失败：{ex.Message}")
                End Try
            Next
            If Raw Is Nothing Then
                RunInUi(Sub() Hint("获取反馈列表失败，请检查网络后重试。", HintType.Red))
                Return
            End If

            Dim Items As New List(Of JObject)
            Try
                Dim Arr = JArray.Parse(Raw)
                For Each Obj In Arr.Cast(Of JObject)()
                    '跳过 PR（GitHub issues API 会一并返回 PR）
                    If Obj("pull_request") IsNot Nothing Then Continue For
                    Items.Add(Obj)
                Next
            Catch ex As Exception
                Logger.Warn(ex, "[Feedback] 解析反馈列表失败")
                RunInUi(Sub() Hint("反馈列表解析失败。", HintType.Red))
                Return
            End Try

            RunInUi(Sub() RenderItems(Items))
        End Sub, "Feedback Load")
    End Sub

    ''' <summary>按 label/state 把 issue 归类到三个分组。</summary>
    Private Sub RenderItems(Items As List(Of JObject))
        Dim Processing As New List(Of JObject)
        Dim Waiting As New List(Of JObject)
        Dim Finished As New List(Of JObject)

        For Each Obj In Items
            Dim Labels = Obj("labels")?.Select(Function(l) If(l("name")?.ToString, "").ToLower).ToList
            Dim State As String = If(Obj("state")?.ToString, "open").ToLower
            Dim IsDone = State = "closed" OrElse
                         (Labels IsNot Nothing AndAlso Labels.Any(Function(l) l.Contains("完成") OrElse l.Contains("done") OrElse l.Contains("已修复")))
            Dim IsProgress = Labels IsNot Nothing AndAlso Labels.Any(Function(l) l.Contains("处理") OrElse l.Contains("progress") OrElse l.Contains("bug"))
            If IsDone Then
                Finished.Add(Obj)
            ElseIf IsProgress Then
                Processing.Add(Obj)
            Else
                Waiting.Add(Obj)
            End If
        Next

        FillPanel(PanProcessing, Processing, "暂无正在处理的反馈")
        FillPanel(PanWaiting, Waiting, "暂无等待处理的反馈")
        FillPanel(PanFinished, Finished, "暂无已完成的反馈")
    End Sub

    Private Sub FillPanel(Panel As StackPanel, Items As List(Of JObject), EmptyText As String)
        If Items.Count = 0 Then
            Panel.Children.Add(New TextBlock With {
                .Text = EmptyText, .FontSize = 12, .Opacity = 0.6, .Margin = New Thickness(0, 6, 0, 6)})
            Return
        End If
        For Each Obj In Items
            Dim Number = If(Obj("number")?.ToString, "")
            Dim Title = If(Obj("title")?.ToString, "")
            Dim User = If(Obj("user")?("login")?.ToString, "")
            Dim DateText = If(Obj("created_at")?.ToString, "")
            If DateText.Length >= 10 Then DateText = DateText.Substring(0, 10)
            Dim Labels = Obj("labels")?.Select(Function(l) If(l("name")?.ToString, "")).ToList
            Dim Category = If(Labels IsNot Nothing AndAlso Labels.Count > 0, Labels(0), "未分类")

            Dim Grid As New Grid With {.Margin = New Thickness(0, 0, 0, 8), .Height = 40}
            Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim Stack As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
            Dim LabTitle As New TextBlock With {
                .Text = Title, .FontSize = 13, .TextTrimming = TextTrimming.CharacterEllipsis,
                .Foreground = New SolidColorBrush(CType(Application.Current.Resources("ColorBrush1"), Color))}
            Dim LabSub As New TextBlock With {
                .Text = $"{Category}  {User} | {DateText}", .FontSize = 11, .Opacity = 0.6, .Margin = New Thickness(0, 2, 0, 0)}
            Stack.Children.Add(LabTitle)
            Stack.Children.Add(LabSub)
            Grid.Children.Add(Stack)
            Dim Btn As New MyButton With {.Text = "查看详情", .Height = 28, .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(10, 0, 0, 0)}
            Grid.SetColumn(Btn, 1)
            Dim Url As String = $"https://github.com/{IssueRepo}/issues/{Number}"
            AddHandler Btn.Click, Sub(sender As Object, args As MouseButtonEventArgs) OpenWebsite(Url)
            Grid.Children.Add(Btn)
            Panel.Children.Add(Grid)
        Next
    End Sub

End Class
