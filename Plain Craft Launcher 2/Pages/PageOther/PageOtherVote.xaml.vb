Imports Newtonsoft.Json.Linq
Imports System.Net

''' <summary>
''' 【PCL TB】新功能投票页：拉取 PECMD-pcl/PCL-TB 仓库带 enhancement 标签的 issues。
''' </summary>
Public Class PageOtherVote

    Private Const IssueRepo As String = "PECMD-pcl/PCL-TB"
    Private Const IssueApi As String = "https://api.github.com/repos/" & IssueRepo & "/issues?state=all&per_page=30&sort=updated&direction=desc"
    Private ReadOnly Mirrors As String() = {"https://ghfast.top/", "https://gh-proxy.com/", "https://ghproxy.net/"}
    Private LoadedOnce As Boolean = False

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If LoadedOnce Then Return
        LoadedOnce = True
        LoadVotes()
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As EventArgs) Handles BtnRefresh.Click
        ModFeedback.ResetCache()
        LoadVotes()
    End Sub

    Private Sub BtnSubmit_Click(sender As Object, e As EventArgs) Handles BtnSubmit.Click
        If Not ModFeedback.IssuesEnabled() Then
            If MyMsgBox("PCL TB 仓库尚未启用 GitHub Issues，无法提交功能建议。" & vbCrLf &
                        "请在 GitHub 仓库设置中开启：Settings → General → Features → Issues。" & vbCrLf &
                        "是否现在打开设置页面？", "无法提交建议", "打开设置", "取消") = 1 Then
                OpenWebsite($"https://github.com/{IssueRepo}/settings")
            End If
            Return
        End If
        OpenWebsite($"https://github.com/{IssueRepo}/issues/new")
    End Sub

    Private Sub LoadVotes()
        If Not ModFeedback.IssuesEnabled() Then
            Hint("PCL TB 仓库未启用 GitHub Issues，请在仓库设置中开启。", HintType.Blue)
            PanVotes.Children.Clear()
            PanVotes.Children.Add(New TextBlock With {
                .Text = "PCL TB 仓库尚未启用 GitHub Issues，因此无法显示功能建议。" & vbCrLf &
                        "请在 GitHub 仓库设置中开启：Settings → General → Features → Issues。" & vbCrLf &
                        "开启后点击「刷新列表」即可加载。",
                .FontSize = 13, .TextWrapping = TextWrapping.Wrap, .Opacity = 0.75, .Margin = New Thickness(0, 8, 0, 8)})
            Return
        End If
        PanVotes.Children.Clear()
        Hint("正在获取功能建议……", Log:=False)
        RunInNewThread(
        Sub()
            Dim Raw As String = Nothing
            For Each Prefix As String In (New String() {""}).Concat(Mirrors)
                Try
                    Dim Req As HttpWebRequest = CType(WebRequest.Create(Prefix & IssueApi), HttpWebRequest)
                    Req.UserAgent = "PCLTB-Vote"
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
                    Logger.Info($"[Vote] {If(Prefix = "", "直连", Prefix)}获取失败：{ex.Message}")
                End Try
            Next
            If Raw Is Nothing Then
                RunInUi(Sub() Hint("获取功能建议失败，请检查网络后重试。", HintType.Red))
                Return
            End If
            Dim Items As New List(Of JObject)
            Try
                For Each Obj In JArray.Parse(Raw).Cast(Of JObject)()
                    If Obj("pull_request") IsNot Nothing Then Continue For
                    Dim Labels = Obj("labels")?.Select(Function(l) If(l("name")?.ToString, "").ToLower).ToList
                    If Labels IsNot Nothing AndAlso Labels.Any(Function(l) l.Contains("enhancement") OrElse l.Contains("新功能") OrElse l.Contains("feature")) Then Items.Add(Obj)
                Next
            Catch ex As Exception
                Logger.Warn(ex, "[Vote] 解析功能建议失败")
                RunInUi(Sub() Hint("功能建议解析失败。", HintType.Red))
                Return
            End Try
            RunInUi(Sub() RenderVotes(Items))
        End Sub, "Vote Load")
    End Sub

    Private Sub RenderVotes(Items As List(Of JObject))
        If Items.Count = 0 Then
            PanVotes.Children.Add(New TextBlock With {
                .Text = "暂无功能建议。前往 GitHub 提出你的想法吧！", .FontSize = 12, .Opacity = 0.6, .Margin = New Thickness(0, 6, 0, 6)})
            Return
        End If
        For Each Obj In Items
            Dim Number = If(Obj("number")?.ToString, "")
            Dim Title = If(Obj("title")?.ToString, "")
            Dim User = If(Obj("user")?("login")?.ToString, "")
            Dim DateText = If(Obj("created_at")?.ToString, "")
            If DateText.Length >= 10 Then DateText = DateText.Substring(0, 10)

            Dim Grid As New Grid With {.Margin = New Thickness(0, 0, 0, 8), .Height = 40}
            Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            Grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim Stack As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
            Stack.Children.Add(New TextBlock With {
                .Text = Title, .FontSize = 13, .TextTrimming = TextTrimming.CharacterEllipsis,
                .Foreground = New SolidColorBrush(CType(Application.Current.Resources("ColorBrush1"), Color))})
            Stack.Children.Add(New TextBlock With {.Text = $"提交者：{User} | {DateText}", .FontSize = 11, .Opacity = 0.6, .Margin = New Thickness(0, 2, 0, 0)})
            Grid.Children.Add(Stack)
            Dim Btn As New MyButton With {.Text = "查看详情", .Height = 28, .Padding = New Thickness(13, 0, 13, 0), .Margin = New Thickness(10, 0, 0, 0)}
            Grid.SetColumn(Btn, 1)
            Dim Url As String = $"https://github.com/{IssueRepo}/issues/{Number}"
            AddHandler Btn.Click, Sub(sender As Object, args As MouseButtonEventArgs) OpenWebsite(Url)
            Grid.Children.Add(Btn)
            PanVotes.Children.Add(Grid)
        Next
    End Sub

End Class
