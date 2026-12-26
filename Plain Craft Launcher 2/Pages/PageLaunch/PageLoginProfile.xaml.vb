Imports System.Windows.Media.Imaging
Imports System.Windows.Controls

'【PCL TB】用户档案页（参照 PCL CE）
Public Class PageLoginProfile

    ''' <summary>正在新建档案（登录成功后由 RefreshPage 捕获）</summary>
    Public Shared IsCreating As Boolean = False

    Public Sub Reload(KeepInput As Boolean)
        RefreshList()
    End Sub

    ''' <summary>刷新档案列表</summary>
    Public Sub RefreshList()
        Try
            ModProfile.ProfileLoad()
            PanProfiles.Children.Clear()
            ' CE 风格：默认显示当前档案卡片，列表隐藏
            PanCurrent.Visibility = Visibility.Visible
            PanList.Visibility = Visibility.Collapsed
            If ModProfile.ProfileItems.Count = 0 Then
                HintProfile.Text = "暂无档案。点击下方按钮新建：正版验证 / 第三方验证 / 离线验证。"
                PanCurrent.Visibility = Visibility.Collapsed
                Return
            End If
            RefreshCurrentCard()
            HintProfile.Text = "选择档案登录。点击档案切换，右键可删除。"
            Dim Cur = ModProfile.ProfileCurrent()
            For Each P In ModProfile.ProfileItems
                Dim Item As New MyListItem With {
                    .Title = P.Name,
                    .Info = ModProfile.ProfileInfo(P) & If(Cur IsNot Nothing AndAlso Cur.Uuid = P.Uuid, " · 当前", ""),
                    .Type = MyListItem.CheckType.Clickable,
                    .Height = 42,
                    .Tag = P,
                    .Logo = ProfileLogo(P)
                }
                Item.ContentHandler = AddressOf ProfileMenuBuild
                AddHandler Item.Click, AddressOf Profile_Click
                PanProfiles.Children.Add(Item)
            Next
        Catch ex As Exception
            Logger.Error(ex, "[Profile] 刷新档案列表失败")
        End Try
    End Sub

    ''' <summary>刷新当前档案卡片（单档案视图）</summary>
    Private Sub RefreshCurrentCard()
        Dim Cur = ModProfile.ProfileCurrent()
        If Cur Is Nothing Then Cur = ModProfile.ProfileItems.FirstOrDefault()
        If Cur Is Nothing Then PanCurrent.Visibility = Visibility.Collapsed : Return
        LabCurName.Text = Cur.Name
        LabCurInfo.Text = ModProfile.ProfileInfo(Cur)
        Try
            Dim HeadPath = PathImage & "Cache\Skin\Head\" & Cur.Name & ".png"
            If IO.File.Exists(HeadPath) AndAlso New IO.FileInfo(HeadPath).Length > 0 Then
                Dim Bmp As New BitmapImage()
                Bmp.BeginInit()
                Bmp.UriSource = New Uri(HeadPath, UriKind.Absolute)
                Bmp.CacheOption = BitmapCacheOption.OnLoad
                Bmp.EndInit()
                Bmp.Freeze()
                HeadBrush.ImageSource = Bmp
            Else
                HeadBrush.ImageSource = Nothing
            End If
        Catch ex As Exception
            HeadBrush.ImageSource = Nothing
        End Try
    End Sub

    ''' <summary>皮肤按钮：跳到皮肤管理（复用现有皮肤页）</summary>
    Private Sub BtnSkin_Click(sender As Object, e As EventArgs) Handles BtnSkin.Click
        Dim Cur = ModProfile.ProfileCurrent()
        If Cur Is Nothing Then Hint("请先选择档案", HintType.Blue) : Return
        Hint("皮肤设置：请在启动页选择对应登录方式后更换皮肤。", HintType.Blue)
    End Sub

    ''' <summary>编辑按钮：改档案名</summary>
    Private Sub BtnEdit_Click(sender As Object, e As EventArgs) Handles BtnEdit.Click
        Dim Cur = ModProfile.ProfileCurrent()
        If Cur Is Nothing Then Hint("请先选择档案", HintType.Blue) : Return
        Dim NewName = MyMsgBoxInput("编辑档案", "输入新的档案名称：", Cur.Name)
        If String.IsNullOrWhiteSpace(NewName) Then Return
        Cur.Name = NewName.Trim
        ModProfile.ProfileUpsert(Cur)
        RefreshList()
        Hint("档案已重命名为：" & Cur.Name, HintType.Green)
    End Sub

    ''' <summary>切换按钮：显示档案列表</summary>
    Private Sub BtnSwitch_Click(sender As Object, e As EventArgs) Handles BtnSwitch.Click
        PanCurrent.Visibility = Visibility.Collapsed
        PanList.Visibility = Visibility.Visible
        HintProfile.Text = "选择档案切换。点档案右侧的删除按钮可移除。"
    End Sub

''' <summary>档案图标：优先用皮肤缓存头颅，否则用默认图标</summary>
    Private Function ProfileLogo(P As ModProfile.ProfileEntry) As String
        Try
            Dim HeadPath = PathImage & "Cache\Skin\Head\" & P.Name & ".png"
            If IO.File.Exists(HeadPath) AndAlso New IO.FileInfo(HeadPath).Length > 0 Then Return HeadPath
        Catch
        End Try
        Select Case P.Type
            Case ModProfile.ProfileType.Microsoft
                Return Nothing '用 Title 前的默认
            Case ModProfile.ProfileType.ThirdParty
                Return Nothing
            Case Else
                Return Nothing
        End Select
    End Function

    ''' <summary>点击档案：切换</summary>
    Private Sub Profile_Click(sender As Object, e As EventArgs)
        Dim P = TryCast(TryCast(sender, MyListItem).Tag, ModProfile.ProfileEntry)
        If P Is Nothing Then Return
        ModProfile.ProfileSelect(P)
        Hint("已切换到档案：" & P.Name, HintType.Green)
        RefreshList()
        '刷新启动页登录 UI
        If FrmLaunchLeft IsNot Nothing Then FrmLaunchLeft.RefreshPage(False, True)
    End Sub

    Private Sub BtnNew_Click(sender As Object, e As EventArgs) Handles BtnNew.Click
        Dim Choice As Integer? = Nothing
        RunInUiWait(Sub()
                        Dim Selections As New List(Of IMyRadio) From {
                            New MyListItem With {.Title = "正版验证", .Type = MyListItem.CheckType.RadioBox, .Logo = Logo.IconButtonShield},
                            New MyListItem With {.Title = "第三方验证", .Type = MyListItem.CheckType.RadioBox, .Logo = Logo.IconButtonCard},
                            New MyListItem With {.Title = "离线验证", .Type = MyListItem.CheckType.RadioBox, .Logo = Logo.IconButtonOffline}
                        }
                        Choice = MyMsgBoxSelect(Selections, "新建档案 - 选择验证类型", "继续", "取消")
                    End Sub)
        If Choice Is Nothing Then Return
        Dim LoginType As McLoginType
        Select Case Choice.Value
            Case 0
                LoginType = McLoginType.Ms
            Case 1
                LoginType = McLoginType.Auth
            Case 2
                LoginType = McLoginType.Legacy
            Case Else
                Return
        End Select
        '标记正在新建，跳到对应登录页；登录成功后由 RefreshPage 捕获存为档案
        IsCreating = True
        Settings.Set("LoginType", LoginType)
        If FrmLaunchLeft IsNot Nothing Then
            '切回普通登录页模式并跳到对应登录页
            Settings.Set("LoginPageType", 0)
            FrmLaunchLeft.RefreshPage(True, True)
        End If
        Hint("请在左侧完成登录，成功后将自动保存为档案。", HintType.Blue)
    End Sub

    ''' <summary>档案项菜单：删除按钮</summary>
    Private Sub ProfileMenuBuild(sender As Object, e As EventArgs)
        Dim Item = TryCast(sender, MyListItem)
        If Item Is Nothing Then Return
        Dim BtnDel As New MyIconButton With {.Logo = Logo.IconButtonDelete, .ToolTip = "删除档案"}
        BtnDel.Tag = Item.Tag
        AddHandler BtnDel.Click, AddressOf ProfileDelete_Click
        Item.Buttons = {BtnDel}
    End Sub

    Private Sub ProfileDelete_Click(sender As Object, e As RoutedEventArgs)
        Dim P = TryCast(sender.Tag, ModProfile.ProfileEntry)
        If P Is Nothing Then Return
        If MyMsgBox("确定删除档案「" & P.Name & "」吗？", "删除档案", "删除", "取消", IsWarn:=True) = 2 Then Return
        ModProfile.ProfileRemove(P)
        RefreshList()
        Hint("已删除档案：" & P.Name, HintType.Green)
    End Sub

End Class
