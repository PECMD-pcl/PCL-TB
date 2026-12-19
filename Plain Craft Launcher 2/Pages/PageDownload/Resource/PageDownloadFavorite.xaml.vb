Imports System.Collections.Generic

''' <summary>
''' 【PCL TB】收藏夹页（支持分类）：左侧收藏夹列表（全部收藏/未分类/自定义），右侧按分类筛选的收藏资源。
''' 支持新建/重命名/删除收藏夹、全选与批量移动。
''' </summary>
Public Class PageDownloadFavorite
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False
    Private CurrentFolder As String = Nothing  'Nothing=全部收藏
    Private SelectedKeys As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private LoadedKeys As New List(Of String)

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If Not IsLoadedOnce Then
            IsLoadedOnce = True
            RefreshFolders()
            LoadList()
        End If
    End Sub

    Private Sub PageEnterRefresh() Handles Me.PageEnter
        If IsLoadedOnce Then
            RefreshFolders()
            LoadList()
        End If
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If IsLoadedOnce Then
            RefreshFolders()
            LoadList()
        End If
    End Sub

#Region "分类列表"

    Private Sub RefreshFolders()
        PanFolders.Children.Clear()
        PanFolders.Children.Add(MakeFolderButton("全部收藏", Nothing))
        PanFolders.Children.Add(MakeFolderButton("未分类", "未分类"))
        For Each FolderName In ModFavorite.GetFolders()
            PanFolders.Children.Add(MakeFolderButton(FolderName, FolderName))
        Next
    End Sub

    Private Function MakeFolderButton(Name As String, Folder As String) As FrameworkElement
        Dim IsCurrent As Boolean = (CurrentFolder Is Nothing AndAlso Folder Is Nothing) OrElse
                                   String.Equals(CurrentFolder, Folder, StringComparison.OrdinalIgnoreCase)
        Dim Btn As New MyButton With {
            .Text = Name,
            .Height = 32,
            .Padding = New Thickness(8, 0, 8, 0),
            .Margin = New Thickness(0, 0, 0, 4),
            .HorizontalAlignment = HorizontalAlignment.Stretch,
            .ColorType = If(IsCurrent, MyButton.ColorState.Highlight, MyButton.ColorState.Normal)
        }
        AddHandler Btn.Click,
            Sub(sender As Object, e As EventArgs)
                CurrentFolder = Folder
                SelectedKeys.Clear()
                RefreshFolders()
                LoadList()
            End Sub
        '自定义分类：右键管理
        If Folder IsNot Nothing AndAlso Folder <> "未分类" Then
            AddHandler Btn.MouseRightButtonUp,
                Sub(sender As Object, e As MouseButtonEventArgs)
                    Dim Choice = MyMsgBox($"收藏夹「{Name}」" & vbCrLf & "第一项 = 重命名，第二项 = 删除，取消 = 关闭", "管理收藏夹", "重命名", "删除", "取消")
                    If Choice = 1 Then
                        Dim NewName = MyMsgBoxInput("重命名收藏夹", "输入新的收藏夹名称", Name)
                        If Not String.IsNullOrEmpty(NewName) AndAlso ModFavorite.RenameFolder(Name, NewName) Then
                            If String.Equals(CurrentFolder, Name, StringComparison.OrdinalIgnoreCase) Then CurrentFolder = NewName
                            Hint("已重命名收藏夹", HintType.Green)
                        Else
                            Hint("重命名失败（名称重复或无效）", HintType.Red)
                        End If
                    ElseIf Choice = 2 Then
                        If MyMsgBox($"确定删除收藏夹「{Name}」吗？" & vbCrLf & "其中的收藏会移入「未分类」，不会被删除。",
                                    "删除收藏夹", "删除", "取消", IsWarn:=True) = 1 Then
                            ModFavorite.RemoveFolder(Name)
                            If String.Equals(CurrentFolder, Name, StringComparison.OrdinalIgnoreCase) Then CurrentFolder = Nothing
                            Hint("已删除收藏夹", HintType.Green)
                        End If
                    End If
                    RefreshFolders()
                    LoadList()
                End Sub
        End If
        Return Btn
    End Function

    Private Sub BtnAddFolder_Click() Handles BtnAddFolder.Click
        Dim Name = MyMsgBoxInput("新建收藏夹", "输入收藏夹名称")
        If String.IsNullOrWhiteSpace(Name) Then Return
        If ModFavorite.AddFolder(Name) Then
            CurrentFolder = Name.Trim
            Hint($"已新建收藏夹：{Name}", HintType.Green)
        Else
            Hint("新建失败（名称重复或无效）", HintType.Red)
        End If
        RefreshFolders()
        LoadList()
    End Sub

#End Region

#Region "收藏列表"

    Private Sub LoadList()
        PanFavorites.Children.Clear()
        LoadedKeys.Clear()
        SelectedKeys.Clear()

        Dim Keys = ModFavorite.GetByFolder(CurrentFolder)
        LabCurrentFolder.Text = If(CurrentFolder, "全部收藏")
        LabCount.Text = $"共 {Keys.Count} 项"

        If Keys.Count = 0 Then
            HintEmpty.Visibility = Visibility.Visible
            CheckAll.Visibility = Visibility.Collapsed
            BtnBatchMove.Visibility = Visibility.Collapsed
            Return
        End If
        HintEmpty.Visibility = Visibility.Collapsed
        CheckAll.Visibility = Visibility.Visible
        BtnBatchMove.Visibility = Visibility.Visible

        Dim ByPlatform As New Dictionary(Of ResourcePlatforms, List(Of String))
        For Each Key In Keys
            Dim Parts = Key.Split(":"c)
            If Parts.Length <> 2 Then Continue For
            Dim Platform As ResourcePlatforms
            If Not [Enum].TryParse(Parts(0), Platform) Then Continue For
            If Not Platform.Flags().IsSingle Then Continue For
            If Not ByPlatform.ContainsKey(Platform) Then ByPlatform(Platform) = New List(Of String)
            ByPlatform(Platform).Add(Parts(1))
        Next

        '[PCL TB] 联网加载必须在后台线程（TB 禁止在 UI 线程发网络请求）
        Dim FolderName As String = CurrentFolder
        RunInThread(
        Sub()
            Dim Projects As New List(Of ResourceProject)
            For Each Pair In ByPlatform
                Try
                    Projects.AddRange(ResourceProject.FromProjectIds(Pair.Value, Pair.Key))
                Catch ex As Exception
                    Logger.Warn(ex, $"[收藏夹] 加载 {Pair.Key} 资源失败")
                End Try
            Next
            RunInUi(
            Sub()
                '用户可能已切换分类，丢弃过期结果
                If Not String.Equals(FolderName, CurrentFolder, StringComparison.OrdinalIgnoreCase) Then Return
                If Projects.Count = 0 Then
                    PanFavorites.Children.Add(New TextBlock With {
                        .Text = "收藏的资源加载失败，请检查网络后重试。",
                        .FontSize = 12, .Foreground = New SolidColorBrush(New MyColor("#909090"))})
                    Return
                End If

                For Each Project In Projects
                    Dim Key = ModFavorite.MakeKey(Project)
                    Dim Card = Project.ToResourceItem(True, True)
                    LoadedKeys.Add(Key)
                    PanFavorites.Children.Add(Card)

                    Dim Chk As New MyCheckBox With {
                        .Text = "",
                        .Height = 24,
                        .HorizontalAlignment = HorizontalAlignment.Right,
                        .VerticalAlignment = VerticalAlignment.Top,
                        .Margin = New Thickness(0, 0, 8, 0),
                        .ToolTip = "勾选后可批量移动分类"
                    }
                    AddHandler Chk.Change, Sub(sender As Object, user As Boolean)
                                               If Chk.Checked Then SelectedKeys.Add(Key) Else SelectedKeys.Remove(Key)
                                               LabCount.Text = $"共 {Keys.Count} 项 · 已选 {SelectedKeys.Count} 项"
                                           End Sub
                    PanFavorites.Children.Add(Chk)
                Next
            End Sub)
        End Sub)
    End Sub

    Private Sub CheckAll_Change(sender As Object, user As Boolean) Handles CheckAll.Change
        SelectedKeys.Clear()
        If CheckAll.Checked Then
            For Each Key In LoadedKeys
                SelectedKeys.Add(Key)
            Next
        End If
        '同步所有单项勾选框（PanFavorites 交替存放 Card / CheckBox）
        For Each ChildItem In PanFavorites.Children
            Dim Chk = TryCast(ChildItem, MyCheckBox)
            If Chk IsNot Nothing Then Chk.Checked = CheckAll.Checked
        Next
        LabCount.Text = $"共 {ModFavorite.GetByFolder(CurrentFolder).Count} 项 · 已选 {SelectedKeys.Count} 项"
    End Sub

    Private Sub BtnBatchMove_Click() Handles BtnBatchMove.Click
        If SelectedKeys.Count = 0 Then
            Hint("请先勾选要移动的收藏。", HintType.Blue)
            Return
        End If
        Dim Target = MyMsgBoxInput("批量移动收藏", "将 " & SelectedKeys.Count.ToString() & " 项收藏移动到哪个收藏夹？" & vbCrLf & "留空表示未分类", If(CurrentFolder, ""))
        If Target Is Nothing Then Return
        Target = Target.Trim
        If Target = "" Then Target = "未分类"
        If Target <> "未分类" AndAlso Not ModFavorite.GetFolders().Any(Function(f) String.Equals(f, Target, StringComparison.OrdinalIgnoreCase)) Then
            If Not ModFavorite.AddFolder(Target) Then
                Hint("目标收藏夹不存在且创建失败", HintType.Red)
                Return
            End If
        End If
        ModFavorite.MoveToFolder(SelectedKeys, If(Target = "未分类", "", Target))
        Hint($"已移动 {SelectedKeys.Count} 项收藏", HintType.Green)
        RefreshFolders()
        LoadList()
    End Sub

#End Region

End Class
