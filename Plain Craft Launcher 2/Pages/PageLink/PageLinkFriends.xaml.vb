Imports Newtonsoft.Json.Linq

''' <summary>
''' 【PCL TB】联机好友列表页：
''' - 显示当前 EasyTier 房间内的成员（来自 PageLinkMain.GetOnlineMembers）
''' - 本地好友收藏（存 Settings "LinkFriends"），可添加/删除/备注
''' - 成员可一键加为好友
''' </summary>
Public Class PageLinkFriends
    Implements IRefreshable

    Private Class FriendItem
        Public Property Name As String = ""
        Public Property Note As String = ""
    End Class

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        RefreshAll()
    End Sub

    Private Sub PageEnterRefresh() Handles Me.PageEnter
        RefreshAll()
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        RefreshAll()
    End Sub

    Private Sub RefreshAll()
        RefreshStatus()
        RefreshMembers()
        RefreshFriends()
    End Sub

#Region "连接状态与成员"

    Private Sub RefreshStatus()
        Dim Connected = PageLinkMain.IsLinkConnected
        LabLinkStatus.Text = If(Connected, "已连接联机房间", "未连接联机房间")
        LabMemberCount.Text = If(Connected, $"成员 {If(FrmLinkMain Is Nothing, New List(Of PageLinkMain.OnlineMember), FrmLinkMain.GetOnlineMembers()).Count} 人", "")
        HintNotConnected.Visibility = If(Connected, Visibility.Collapsed, Visibility.Visible)
    End Sub

    Private Sub RefreshMembers()
        PanMembers.Children.Clear()
        Dim Members = If(PageLinkMain.IsLinkConnected, If(FrmLinkMain Is Nothing, New List(Of PageLinkMain.OnlineMember), FrmLinkMain.GetOnlineMembers()), New List(Of PageLinkMain.OnlineMember))
        LabMembersEmpty.Visibility = If(Members.Count > 0, Visibility.Collapsed, Visibility.Visible)
        For Each M In Members
            PanMembers.Children.Add(BuildMemberRow(M))
        Next
    End Sub

    Private Function BuildMemberRow(M As PageLinkMain.OnlineMember) As FrameworkElement
        Dim Card As New Border With {
            .CornerRadius = New CornerRadius(6),
            .Margin = New Thickness(0, 0, 0, 8),
            .Padding = New Thickness(12, 10, 12, 10)
        }
        Card.SetResourceReference(Border.BackgroundProperty, "ColorBrush8")

        Dim Layout As New Grid
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        Dim Info As New StackPanel
        Dim LabName As New TextBlock With {
            .Text = M.Name & If(M.IsHost, "  [房主]", ""),
            .FontSize = 14,
            .TextTrimming = TextTrimming.CharacterEllipsis
        }
        LabName.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Info.Children.Add(LabName)
        Dim LabDetail As New TextBlock With {
            .Text = $"延迟 {M.Ping:0} ms" & If(M.Relayed, " · 中继", " · 直连") & If(M.Ip <> "", " · " & M.Ip, ""),
            .FontSize = 11.5,
            .Margin = New Thickness(0, 4, 0, 0)
        }
        LabDetail.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray3")
        Info.Children.Add(LabDetail)
        Layout.Children.Add(Info)

        Dim BtnAdd As New MyButton With {
            .Text = "加为好友",
            .Padding = New Thickness(12, 0, 12, 0),
            .Height = 30,
            .Margin = New Thickness(10, 0, 0, 0),
            .ToolTip = "把这个成员加入本地好友列表"
        }
        Grid.SetColumn(BtnAdd, 1)
        AddHandler BtnAdd.Click, Sub(sender As Object, e As EventArgs) AddFriend(M.Name, "")
        Layout.Children.Add(BtnAdd)

        Card.Child = Layout
        Return Card
    End Function

#End Region

#Region "本地好友"

    Private Function LoadFriends() As List(Of FriendItem)
        Dim Raw = Settings.Get(Of String)("LinkFriends")
        Dim Result As New List(Of FriendItem)
        If String.IsNullOrEmpty(Raw) Then Return Result
        Try
            Dim Arr = JArray.Parse(Raw)
            For Each Tok In Arr
                Dim Obj = TryCast(Tok, JObject)
                If Obj Is Nothing Then Continue For
                Dim N = If(Obj("name")?.ToString, "")
                If N = "" Then Continue For
                Result.Add(New FriendItem With {.Name = N, .Note = If(Obj("note")?.ToString, "")})
            Next
        Catch ex As Exception
            Logger.Warn(ex, "[联机好友] 解析好友列表失败")
        End Try
        Return Result
    End Function

    Private Sub SaveFriends(Items As List(Of FriendItem))
        Dim Arr As New JArray()
        For Each Item In Items
            Arr.Add(New JObject From {{"name", Item.Name}, {"note", Item.Note}})
        Next
        Settings.Set("LinkFriends", Arr.ToString(Newtonsoft.Json.Formatting.None))
    End Sub

    Private Sub RefreshFriends()
        PanFriends.Children.Clear()
        Dim Items = LoadFriends()
        LabFriendsEmpty.Visibility = If(Items.Count > 0, Visibility.Collapsed, Visibility.Visible)
        For Each F In Items
            PanFriends.Children.Add(BuildFriendRow(F))
        Next
    End Sub

    Private Function BuildFriendRow(F As FriendItem) As FrameworkElement
        Dim Card As New Border With {
            .CornerRadius = New CornerRadius(6),
            .Margin = New Thickness(0, 0, 0, 8),
            .Padding = New Thickness(12, 10, 12, 10)
        }
        Card.SetResourceReference(Border.BackgroundProperty, "ColorBrush8")

        Dim Layout As New Grid
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        Dim Info As New StackPanel
        Dim LabName As New TextBlock With {.Text = F.Name, .FontSize = 14, .TextTrimming = TextTrimming.CharacterEllipsis}
        LabName.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Info.Children.Add(LabName)
        If F.Note <> "" Then
            Dim LabNote As New TextBlock With {.Text = F.Note, .FontSize = 11.5, .Margin = New Thickness(0, 4, 0, 0)}
            LabNote.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray3")
            Info.Children.Add(LabNote)
        End If
        Layout.Children.Add(Info)

        Dim BtnDel As New MyButton With {
            .Text = "删除",
            .Padding = New Thickness(12, 0, 12, 0),
            .Height = 30,
            .Margin = New Thickness(10, 0, 0, 0)
        }
        Grid.SetColumn(BtnDel, 1)
        AddHandler BtnDel.Click,
            Sub(sender As Object, e As EventArgs)
                Dim Items = LoadFriends()
                Items.RemoveAll(Function(i) String.Equals(i.Name, F.Name, StringComparison.OrdinalIgnoreCase))
                SaveFriends(Items)
                Hint($"已删除好友：{F.Name}", HintType.Green)
                RefreshFriends()
            End Sub
        Layout.Children.Add(BtnDel)

        Card.Child = Layout
        Return Card
    End Function

    Private Sub AddFriend(Name As String, Note As String)
        If String.IsNullOrWhiteSpace(Name) Then Return
        Dim Items = LoadFriends()
        If Items.Any(Function(i) String.Equals(i.Name, Name, StringComparison.OrdinalIgnoreCase)) Then
            Hint("这个好友已经在列表里了。", HintType.Blue)
            Return
        End If
        Items.Add(New FriendItem With {.Name = Name.Trim, .Note = Note})
        SaveFriends(Items)
        Hint($"已添加好友：{Name}", HintType.Green)
        RefreshFriends()
    End Sub

    Private Sub BtnAddFriend_Click() Handles BtnAddFriend.Click
        Dim Name = TextFriendName.Text.Trim
        If Name = "" Then
            Hint("请输入好友名称或 IP。", HintType.Blue)
            Return
        End If
        AddFriend(Name, "")
        TextFriendName.Text = ""
    End Sub

#End Region

End Class
