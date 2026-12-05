Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' 游戏实例服务器页：管理该版本的服务器列表，探测 MOTD/人数/延迟，可复制地址或加入游戏。
''' 对齐 PCL CE 2.15.1 的 PageInstanceServer 功能（用 PCL 配置存 JSON，绕开 servers.dat/NBT 依赖）。
''' </summary>
Public Class PageInstanceServer
    Implements IRefreshable

    Private Class ServerEntry
        Public Property Name As String = ""
        Public Property Address As String = ""
        Public Property Port As Integer = 25565
        Public Property Card As UIElement = Nothing
    End Class

    Private ReadOnly Servers As New List(Of ServerEntry)
    Private IsLoadedOnce As Boolean = False
    Private CurrentKeyword As String = ""

    Private Function GetStorageKey() As String
        Return "VersionServerList"
    End Function

#Region "加载与存储"

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If PageInstanceLeft.Instance Is Nothing Then Return
        LoadServers()
        RebuildCards()
        PingAll()
        IsLoadedOnce = True
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If Not IsLoadedOnce Then Return
        LoadServers()
        RebuildCards()
        PingAll()
    End Sub

    Private Sub LoadServers()
        Servers.Clear()
        If PageInstanceLeft.Instance Is Nothing Then Return
        Try
            Dim Raw = Settings.Get(Of String)(GetStorageKey(), Instance:=PageInstanceLeft.Instance)
            If Not String.IsNullOrEmpty(Raw) Then
                Dim Arr = JArray.Parse(Raw)
                For Each Item In Arr
                    Servers.Add(New ServerEntry With {
                        .Name = If(Item("name")?.ToString, ""),
                        .Address = If(Item("address")?.ToString, ""),
                        .Port = If(Item("port")?.Value(Of Integer), 25565)
                    })
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[Server] 读取服务器列表失败")
        End Try
    End Sub

    Private Sub SaveServers()
        If PageInstanceLeft.Instance Is Nothing Then Return
        Try
            Dim Arr As New JArray()
            For Each S In Servers
                Arr.Add(New JObject From {
                    {"name", S.Name}, {"address", S.Address}, {"port", S.Port}
                })
            Next
            Settings.Set(GetStorageKey(), Arr.ToString(Formatting.None), Instance:=PageInstanceLeft.Instance)
        Catch ex As Exception
            Logger.Warn(ex, "[Server] 保存服务器列表失败")
        End Try
    End Sub

#End Region

#Region "UI 构建"

    Private Sub SearchBox_TextChanged(sender As Object, e As EventArgs) Handles SearchBox.TextChanged
        CurrentKeyword = If(SearchBox.Text, "").Trim()
        ApplyFilter()
    End Sub

    ''' <summary>按关键词过滤服务器卡片（不会重新 ping）。</summary>
    Private Sub ApplyFilter()
        Dim VisibleCount = 0
        For Each S In Servers
            If S.Card Is Nothing Then Continue For
            Dim Match = String.IsNullOrEmpty(CurrentKeyword) OrElse
                        S.Name.IndexOf(CurrentKeyword, StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                        S.Address.IndexOf(CurrentKeyword, StringComparison.OrdinalIgnoreCase) >= 0
            S.Card.Visibility = If(Match, Visibility.Visible, Visibility.Collapsed)
            If Match Then VisibleCount += 1
        Next
        LabCount.Text = If(String.IsNullOrEmpty(CurrentKeyword),
            $"共 {Servers.Count} 个",
            $"找到 {VisibleCount} / {Servers.Count} 个")
    End Sub

    ''' <summary>卡片 UI 元素引用（避免异步回调时查找失效）。</summary>
    Private Class CardRefs
        Public Motd As TextBlock
        Public Players As TextBlock
        Public Signal As StackPanel
    End Class
    Private ReadOnly UiRefs As New Dictionary(Of ServerEntry, CardRefs)

    Private Sub RebuildCards()
        UiRefs.Clear()
        PanServers.Children.Clear()
        PanNoServer.Visibility = If(Servers.Count = 0, Visibility.Visible, Visibility.Collapsed)
        PanContent.Visibility = If(Servers.Count = 0, Visibility.Collapsed, Visibility.Visible)
        For Each S In Servers
            Dim Card = BuildServerCard(S)
            S.Card = Card
            PanServers.Children.Add(Card)
            UiRefs(S) = New CardRefs With {
                .Motd = TryCast(FindDescendant(Card, "ServerStatus"), TextBlock),
                .Players = TryCast(FindDescendant(Card, "ServerPlayers"), TextBlock),
                .Signal = TryCast(FindDescendant(Card, "ServerSignal"), StackPanel)
            }
        Next
        ApplyFilter()
    End Sub

    ''' <summary>构建服务器卡片（PCL CE 风格：图标+人数 | 名称+MOTD | 操作按钮）。</summary>
    Private Function BuildServerCard(S As ServerEntry) As UIElement
        Dim Card As New Border With {
            .Margin = New Thickness(0, 0, 0, 10), .CornerRadius = New CornerRadius(6),
            .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
            .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")), .Padding = New Thickness(16, 12, 12, 12),
            .Tag = S
        }
        Dim G As New Grid
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        '第一列：服务器图标 + 信号条 + 人数
        Dim IconCol As New StackPanel With {.Orientation = Orientation.Vertical, .Margin = New Thickness(0, 0, 16, 0), .VerticalAlignment = VerticalAlignment.Center}
        '服务器图标（favicon 或默认字母）
        Dim IconBorder As New Border With {.Width = 48, .Height = 48, .CornerRadius = New CornerRadius(4), .Background = New SolidColorBrush(New MyColor("#6A5ACD"))}
        '【PCL TB】空 Name / 空 Address 时取首字母会抛 InvalidOperationException，加保护
        Dim InitialSource As String = If(S.Name, "")
        If String.IsNullOrEmpty(InitialSource) Then InitialSource = If(S.Address, "")
        If String.IsNullOrEmpty(InitialSource) Then InitialSource = "?"
        Dim Initial = InitialSource.First().ToString().ToUpper()
        Dim IconTb As New TextBlock With {.Text = Initial, .FontSize = 22, .FontWeight = FontWeights.Bold, .Foreground = Brushes.White, .HorizontalAlignment = HorizontalAlignment.Center, .VerticalAlignment = VerticalAlignment.Center}
        IconBorder.Child = IconTb
        IconCol.Children.Add(IconBorder)
        '信号条（初始空白，ping 后填充）
        Dim SignalBar As New StackPanel With {.Orientation = Orientation.Horizontal, .Margin = New Thickness(0, 4, 0, 0), .HorizontalAlignment = HorizontalAlignment.Center, .Name = "ServerSignal"}
        For i = 1 To 4
            SignalBar.Children.Add(New Border With {.Width = 6, .Height = 3 + i * 3, .CornerRadius = New CornerRadius(1, 1, 0, 0), .Background = New SolidColorBrush(New MyColor("#D0D0D0")), .Margin = New Thickness(1, 0, 1, 0)})
        Next
        IconCol.Children.Add(SignalBar)
        '人数
        Dim PlayerTb As New TextBlock With {.Text = "? / ?", .FontSize = 11, .Foreground = New SolidColorBrush(New MyColor("#808080")), .HorizontalAlignment = HorizontalAlignment.Center, .Margin = New Thickness(0, 2, 0, 0), .Name = "ServerPlayers"}
        IconCol.Children.Add(PlayerTb)
        Grid.SetColumn(IconCol, 0)
        G.Children.Add(IconCol)

        '第二列：名称 + MOTD + 描述
        Dim MidCol As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
        Dim NameTb As New TextBlock With {
            .Text = If(String.IsNullOrEmpty(S.Name), S.Address, S.Name),
            .FontSize = 15, .FontWeight = FontWeights.Bold,
            .Foreground = New SolidColorBrush(New MyColor("#303030"))
        }
        MidCol.Children.Add(NameTb)
        Dim MotdTb As New TextBlock With {.Text = "正在检测服务器状态……", .FontSize = 13,
            .Foreground = New SolidColorBrush(New MyColor("#808080")), .Margin = New Thickness(0, 3, 0, 0),
            .Name = "ServerStatus", .TextWrapping = TextWrapping.Wrap}
        MidCol.Children.Add(MotdTb)
        Dim AddrTb As New TextBlock With {.Text = S.Address & ":" & S.Port, .FontSize = 11,
            .Foreground = New SolidColorBrush(New MyColor("#B0B0B0")), .Margin = New Thickness(0, 2, 0, 0)}
        MidCol.Children.Add(AddrTb)
        Grid.SetColumn(MidCol, 1)
        G.Children.Add(MidCol)

        '第三列：操作按钮
        Dim BtnCol As New StackPanel With {.Orientation = Orientation.Horizontal, .VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(8, 0, 0, 0)}
        BtnCol.Children.Add(BuildIconButton("▶", Sub() JoinServer(S), "#4CAF50", "加入游戏"))
        BtnCol.Children.Add(BuildIconButton("⚙", Sub() EditServer(S), "#9E9E9E", "编辑"))
        BtnCol.Children.Add(BuildIconButton("✕", Sub() DeleteServer(S), "#E57373", "删除"))
        Grid.SetColumn(BtnCol, 2)
        G.Children.Add(BtnCol)

        Card.Child = G
        Return Card
    End Function

    ''' <summary>圆形图标按钮（PCL CE 风格）。</summary>
    Private Function BuildIconButton(Symbol As String, Action As Action, ColorHex As String, ToolTip As String) As UIElement
        Dim Btn As New Border With {
            .Width = 34, .Height = 34, .CornerRadius = New CornerRadius(17),
            .Background = New SolidColorBrush(New MyColor(ColorHex)), .Margin = New Thickness(4, 0, 4, 0),
            .Cursor = Cursors.Hand, .ToolTip = ToolTip
        }
        Btn.Child = New TextBlock With {.Text = Symbol, .FontSize = 14, .Foreground = Brushes.White, .HorizontalAlignment = HorizontalAlignment.Center, .VerticalAlignment = VerticalAlignment.Center}
        AddHandler Btn.MouseLeftButtonUp, Sub(sender, e) Action()
        Return Btn
    End Function

    Private Function FindCard(S As ServerEntry) As Border
        For Each Item In PanServers.Children.OfType(Of Border)()
            If Item.Tag Is S Then Return Item
        Next
        Return Nothing
    End Function

    ''' <summary>递归查找指定名称的子元素（适配 Grid 布局）。</summary>
    Private Function FindDescendant(Parent As UIElement, TargetName As String) As FrameworkElement
        If Parent Is Nothing Then Return Nothing
        Dim FE = TryCast(Parent, FrameworkElement)
        If FE IsNot Nothing AndAlso FE.Name = TargetName Then Return FE
        Dim Panel = TryCast(Parent, Panel)
        If Panel IsNot Nothing Then
            For i As Integer = 0 To Panel.Children.Count - 1
                Dim Found = FindDescendant(Panel.Children(i), TargetName)
                If Found IsNot Nothing Then Return Found
            Next
        End If
        'Border 继承自 Decorator，用 Child 属性（不是 Content）
        Dim Dec = TryCast(Parent, Decorator)
        If Dec IsNot Nothing Then
            Dim Found = FindDescendant(Dec.Child, TargetName)
            If Found IsNot Nothing Then Return Found
        End If
        Dim ContentCtrl = TryCast(Parent, ContentControl)
        If ContentCtrl IsNot Nothing Then
            Dim Found = FindDescendant(TryCast(ContentCtrl.Content, UIElement), TargetName)
            If Found IsNot Nothing Then Return Found
        End If
        Return Nothing
    End Function

    Private Function FindStatus(S As ServerEntry) As TextBlock
        Dim Card = FindCard(S)
        If Card Is Nothing Then Return Nothing
        Return TryCast(FindDescendant(Card, "ServerStatus"), TextBlock)
    End Function

#End Region

#Region "Ping"

    Private Sub PingAll()
        If Servers.Count = 0 Then Return
        For Each S In Servers
            Dim Target = S
            Dim Refs As CardRefs = Nothing
            UiRefs.TryGetValue(Target, Refs)
            If Refs Is Nothing Then Continue For
            Task.Run(Sub()
                         '【PCL TB】去掉双重 Task.Run：外层已在线程池，直接同步 Ping 即可
                         Dim R As ModMcPing.Result
                         Try
                             R = ModMcPing.Ping(Target.Address, Target.Port)
                         Catch ex As Exception
                             R = New ModMcPing.Result With {.ErrorMessage = ex.Message}
                         End Try
                         Try
                             RunInUi(Sub()
                                         If Refs.Motd IsNot Nothing Then
                                             If R.Success Then
                                                 Refs.Motd.Text = CleanMotdText(If(String.IsNullOrEmpty(R.Motd), R.VersionName, R.Motd))
                                                 Refs.Motd.Foreground = New SolidColorBrush(New MyColor("#2E7D32"))
                                             Else
                                                 Refs.Motd.Text = "无法连接：" & R.ErrorMessage
                                                 Refs.Motd.Foreground = New SolidColorBrush(New MyColor("#B71C1C"))
                                             End If
                                         End If
                                         If Refs.Players IsNot Nothing Then
                                             Refs.Players.Text = If(R.Success, $"{R.PlayersOnline} / {R.PlayersMax}", "- / -")
                                         End If
                                         If Refs.Signal IsNot Nothing AndAlso R.Success Then
                                             Dim SigColor = If(R.Latency < 200, "#4CAF50", If(R.Latency < 500, "#FFC107", "#F44336"))
                                             For i As Integer = 0 To Refs.Signal.Children.Count - 1
                                                 Dim Bar = TryCast(Refs.Signal.Children(i), Border)
                                                 If Bar IsNot Nothing Then Bar.Background = New SolidColorBrush(New MyColor(SigColor))
                                             Next
                                         End If
                                     End Sub)
                         Catch ex As Exception
                             Logger.Warn(ex, "[Server] 更新UI失败")
                         End Try
                     End Sub)
        Next
    End Sub

#End Region

    ''' <summary>
    ''' 【PCL TB】清理 MOTD 中的 § 颜色码与不可见控制符，避免显示为方块或乱码。
    ''' </summary>
    Private Shared Function CleanMotdText(Text As String) As String
        If String.IsNullOrEmpty(Text) Then Return ""
        Dim Sb As New Text.StringBuilder()
        Dim i As Integer = 0
        While i < Text.Length
            '§X：跳过 § 及其后一个格式/颜色字符
            If Text(i) = "§"c AndAlso i + 1 < Text.Length Then
                i += 2
                Continue While
            End If
            Dim Ch As Char = Text(i)
            '去掉不可见控制符（保留换行和制表）
            If Char.IsControl(Ch) AndAlso Ch <> ControlChars.Lf AndAlso Ch <> ControlChars.Cr AndAlso Ch <> ControlChars.Tab Then
                i += 1
                Continue While
            End If
            Sb.Append(Ch)
            i += 1
        End While
        Return Sb.ToString().Replace(vbCrLf, " ").Replace(vbLf, " ").Replace(vbCr, " ")
    End Function

#Region "操作"

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click, BtnRefreshTop.Click
        PingAll()
    End Sub

    Private Sub BtnAdd_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnAdd.Click, BtnAddTop.Click
        '分步输入：先名称，后地址（PCL CE 风格，用 PCL 原生 MyMsgBoxInput）
        Dim ServerName = MyMsgBoxInput("编辑服务器信息", "请输入新的服务器名称：", HintText:="我的服务器")
        If ServerName Is Nothing Then Return '用户取消
        Dim ServerAddr = MyMsgBoxInput("编辑服务器信息", "请输入新的服务器地址：", HintText:="mc.example.com:25565")
        If ServerAddr Is Nothing Then Return
        ServerAddr = ServerAddr.Trim()
        If ServerAddr = "" Then Return
        Dim Port As Integer = 25565
        If ServerAddr.Contains(":") Then
            Dim Parts = ServerAddr.Split({":"c}, 2)
            ServerAddr = Parts(0)
            Integer.TryParse(Parts(1), Port)
        End If
        Servers.Add(New ServerEntry With {
            .Name = ServerName.Trim(), .Address = ServerAddr, .Port = Port
        })
        SaveServers()
        RebuildCards()
        PingAll()
        Hint("已添加服务器", HintType.Green)
    End Sub

    Private Sub CopyAddress(S As ServerEntry)
        Try
            Clipboard.SetText($"{S.Address}:{S.Port}")
            Hint("已复制服务器地址", HintType.Green)
        Catch ex As Exception
            Hint("复制失败", HintType.Red)
        End Try
    End Sub

    Private Sub JoinServer(S As ServerEntry)
        Try
            Clipboard.SetText($"{S.Address}:{S.Port}")
            Hint("地址已复制，启动游戏后可在多人游戏里粘贴加入", HintType.Blue)
        Catch ex As Exception
            Hint("复制地址失败", HintType.Red)
        End Try
    End Sub

    Private Sub EditServer(S As ServerEntry)
        '分步输入：先名称，后地址（PCL CE 风格，用 PCL 原生 MyMsgBoxInput）
        Dim ServerName = MyMsgBoxInput("编辑服务器信息", "请输入新的服务器名称：", DefaultInput:=S.Name)
        If ServerName Is Nothing Then Return
        Dim DefaultAddr = If(S.Port = 25565, S.Address, S.Address & ":" & S.Port)
        Dim ServerAddr = MyMsgBoxInput("编辑服务器信息", "请输入新的服务器地址：", DefaultInput:=DefaultAddr)
        If ServerAddr Is Nothing Then Return
        ServerAddr = ServerAddr.Trim()
        If ServerAddr = "" Then Return
        Dim Port As Integer = 25565
        If ServerAddr.Contains(":") Then
            Dim Parts = ServerAddr.Split({":"c}, 2)
            ServerAddr = Parts(0)
            Integer.TryParse(Parts(1), Port)
        End If
        S.Name = ServerName.Trim()
        S.Address = ServerAddr
        S.Port = Port
        SaveServers()
        RebuildCards()
        PingAll()
        Hint("已保存修改", HintType.Green)
    End Sub

    Private Sub DeleteServer(S As ServerEntry)
        Servers.Remove(S)
        SaveServers()
        RebuildCards()
        Hint("已删除服务器", HintType.Green)
    End Sub

#End Region

End Class
