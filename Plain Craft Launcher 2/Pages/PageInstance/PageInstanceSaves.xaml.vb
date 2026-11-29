Imports System.IO
Imports Microsoft.Win32

''' <summary>
''' 游戏实例存档页：扫描 saves 文件夹，读取 level.dat 显示世界信息，支持打开/导入/复制/删除。
''' 对齐 PCL CE 2.15.1 的存档管理（用自写精简 NBT 解析器，避免 fNbt 依赖）。
''' </summary>
Public Class PageInstanceSaves
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False
    Private CurrentKeyword As String = ""

    Private Class SaveItem
        Public Property FolderPath As String = ""
        Public Property Info As ModLevelNbt.LevelInfo = Nothing
        Public Property Card As UIElement = Nothing
    End Class
    Private ReadOnly AllItems As New List(Of SaveItem)

    Private Class CardRefs
        Public Property Name As TextBlock
        Public Property Detail As TextBlock
    End Class
    Private ReadOnly UiRefs As New Dictionary(Of SaveItem, CardRefs)

    Private ReadOnly Property SaveFolder As String
        Get
            Return If(PageInstanceLeft.Instance Is Nothing, "", PageInstanceLeft.Instance.PathIndie & "saves\")
        End Get
    End Property

#Region "加载"

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If PageInstanceLeft.Instance Is Nothing Then Return
        EnsureFolder()
        LoadList()
        IsLoadedOnce = True
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If Not IsLoadedOnce Then Return
        EnsureFolder()
        LoadList()
    End Sub

    Private Sub EnsureFolder()
        Try
            If Not Directory.Exists(SaveFolder) Then Directory.CreateDirectory(SaveFolder)
        Catch ex As Exception
            Logger.Warn(ex, "[Saves] 创建存档目录失败")
        End Try
    End Sub

    Private Sub SearchBox_TextChanged(sender As Object, e As EventArgs) Handles SearchBox.TextChanged
        CurrentKeyword = If(SearchBox.Text, "").Trim()
        ApplyFilter() '只切卡片可见性，不重扫目录、不重读 level.dat
    End Sub

    ''' <summary>按关键词过滤已有卡片（搜索时用，避免重复读 level.dat）。</summary>
    Private Sub ApplyFilter()
        Dim VisibleCount = 0
        For Each Item In AllItems
            If Item.Card Is Nothing Then Continue For
            Dim Name = IO.Path.GetFileName(Item.FolderPath)
            Dim WorldName = If(Item.Info IsNot Nothing, Item.Info.LevelName, "")
            Dim Match = String.IsNullOrEmpty(CurrentKeyword) OrElse
                        Name.IndexOf(CurrentKeyword, StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                        WorldName.IndexOf(CurrentKeyword, StringComparison.OrdinalIgnoreCase) >= 0
            Item.Card.Visibility = If(Match, Visibility.Visible, Visibility.Collapsed)
            If Match Then VisibleCount += 1
        Next
        LabCount.Text = If(String.IsNullOrEmpty(CurrentKeyword),
            $"共 {AllItems.Count} 个存档",
            $"找到 {VisibleCount} / {AllItems.Count} 个存档")
    End Sub

#End Region

#Region "列表"

    Private Sub LoadList()
        UiRefs.Clear()
        AllItems.Clear()
        PanList.Children.Clear()
        If SaveFolder = "" Then Return

        Dim Folders As New List(Of String)
        Try
            If Directory.Exists(SaveFolder) Then
                For Each D In Directory.GetDirectories(SaveFolder)
                    If File.Exists(IO.Path.Combine(D, "level.dat")) Then Folders.Add(D)
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[Saves] 扫描存档失败")
        End Try
        Folders.Sort(Function(a, b) New FileInfo(IO.Path.Combine(b, "level.dat")).LastWriteTime.CompareTo(New FileInfo(IO.Path.Combine(a, "level.dat")).LastWriteTime))

        PanNoItem.Visibility = If(Folders.Count = 0, Visibility.Visible, Visibility.Collapsed)
        PanContent.Visibility = If(PanNoItem.Visibility = Visibility.Visible, Visibility.Collapsed, Visibility.Visible)

        For Each Folder In Folders
            Dim Item As New SaveItem With {.FolderPath = Folder}
            Dim Card = BuildCard(Item)
            Item.Card = Card
            PanList.Children.Add(Card)
            AllItems.Add(Item)
            '后台读 level.dat，直接更新卡片引用（不在回调里查找）
            Dim Target = Item
            Dim Reads = UiRefs(Target)
            Task.Run(Sub()
                         Dim Info = ModLevelNbt.ReadLevelDat(IO.Path.Combine(Target.FolderPath, "level.dat"))
                         Target.Info = Info
                         RunInUi(Sub()
                                     ApplyInfo(Reads, Info, Target)
                                     ApplyFilter() '世界名读出后可能命中搜索，重新过滤
                                 End Sub)
                     End Sub)
        Next
        ApplyFilter()
    End Sub

    Private Function BuildCard(Item As SaveItem) As UIElement
        Dim FolderName = IO.Path.GetFileName(Item.FolderPath)
        Dim Card As New Border With {
            .Margin = New Thickness(0, 0, 0, 8), .CornerRadius = New CornerRadius(4),
            .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
            .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")), .Padding = New Thickness(14, 10, 10, 10)
        }
        Dim G As New Grid
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        Dim Left As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
        Dim NameTb As New TextBlock With {.Text = FolderName, .FontSize = 14, .FontWeight = FontWeights.Bold,
            .Foreground = New SolidColorBrush(New MyColor("#303030"))}
        Left.Children.Add(NameTb)
        Dim DetailTb As New TextBlock With {.Text = "正在读取存档信息……", .FontSize = 11,
            .Foreground = New SolidColorBrush(New MyColor("#909090")), .Margin = New Thickness(0, 2, 0, 0)}
        Left.Children.Add(DetailTb)
        Grid.SetColumn(Left, 0)
        G.Children.Add(Left)

        Dim BtnCol As New StackPanel With {.Orientation = Orientation.Horizontal, .VerticalAlignment = VerticalAlignment.Center}
        BtnCol.Children.Add(BuildSmallButton("打开", Sub() OpenInExplorer(Item.FolderPath)))
        BtnCol.Children.Add(BuildSmallButton("复制", Sub() CopySave(Item)))
        BtnCol.Children.Add(BuildSmallButton("删除", Sub() DeleteSave(Item)))
        Grid.SetColumn(BtnCol, 1)
        G.Children.Add(BtnCol)

        Card.Child = G
        UiRefs(Item) = New CardRefs With {.Name = NameTb, .Detail = DetailTb}
        Return Card
    End Function

    Private Sub ApplyInfo(Refs As CardRefs, Info As ModLevelNbt.LevelInfo, Item As SaveItem)
        If Refs Is Nothing OrElse Info Is Nothing Then Return
        If Refs.Name IsNot Nothing AndAlso Not String.IsNullOrEmpty(Info.LevelName) AndAlso Info.LevelName <> IO.Path.GetFileName(Item.FolderPath) Then
            Refs.Name.Text = Info.LevelName
        End If
        If Refs.Detail IsNot Nothing Then
            If Info.Success Then
                Dim ModeName = If(Info.GameType = 0, "创造", If(Info.GameType = 1, "生存", If(Info.GameType = 2, "冒险", "旁观")))
                Dim LastTime = If(Info.LastPlayed > 0, DateTimeOffset.FromUnixTimeMilliseconds(Info.LastPlayed).LocalDateTime.ToString("yyyy-MM-dd HH:mm"), "未知")
                Refs.Detail.Text = $"{ModeName}　|　难度 {Info.Difficulty}　|　最后游玩 {LastTime}"
                Refs.Detail.Foreground = New SolidColorBrush(New MyColor("#707070"))
            Else
                Refs.Detail.Text = "无法读取 level.dat：" & Info.ErrorMessage
                Refs.Detail.Foreground = New SolidColorBrush(New MyColor("#B71C1C"))
            End If
        End If
    End Sub

    Private Function BuildSmallButton(Text As String, Action As Action) As UIElement
        Dim Btn As New Border With {
            .Cursor = Cursors.Hand, .CornerRadius = New CornerRadius(3),
            .Background = New SolidColorBrush(New MyColor("#EDF4FF")),
            .Padding = New Thickness(10, 4, 10, 4), .Margin = New Thickness(0, 0, 8, 0)
        }
        Btn.Child = New TextBlock With {.Text = Text, .FontSize = 12, .Foreground = New SolidColorBrush(New MyColor("#2D7DE0"))}
        AddHandler Btn.MouseLeftButtonUp, Sub(sender, e) Action()
        Return Btn
    End Function

#End Region

#Region "操作"

    Private Sub OpenInExplorer(Path As String)
        Try
            If Directory.Exists(Path) Then OpenExplorer(Path)
        Catch ex As Exception
            Hint("打开文件夹失败", HintType.Red)
        End Try
    End Sub

    Private Sub CopySave(Item As SaveItem)
        Try
            Dim Dlg As New System.Windows.Forms.FolderBrowserDialog With {.Description = "选择复制到哪里"}
            If Dlg.ShowDialog() <> System.Windows.Forms.DialogResult.OK Then Return
            Dim Dest = IO.Path.Combine(Dlg.SelectedPath, IO.Path.GetFileName(Item.FolderPath))
            Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(Item.FolderPath, Dest, True)
            Hint("存档已复制", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Saves] 复制存档失败")
            Hint("复制失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DeleteSave(Item As SaveItem)
        If MyMsgBox($"确定要删除存档「{IO.Path.GetFileName(Item.FolderPath)}」吗？此操作会将其移入回收站。", "删除存档", "删除", "取消") <> 1 Then Return
        Try
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(Item.FolderPath,
                Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
            LoadList()
            Hint("已将存档移入回收站", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Saves] 删除存档失败")
            Hint("删除失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnOpenFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpenFolder.Click, BtnOpenFolderTop.Click
        EnsureFolder()
        OpenExplorer(SaveFolder)
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        LoadList()
    End Sub

    Private Sub BtnImport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImport.Click, BtnImportTop.Click
        Try
            EnsureFolder()
            Dim Dlg As New System.Windows.Forms.FolderBrowserDialog With {.Description = "选择要导入的存档文件夹"}
            If Dlg.ShowDialog() <> System.Windows.Forms.DialogResult.OK Then Return
            Dim Src = Dlg.SelectedPath
            If Not File.Exists(IO.Path.Combine(Src, "level.dat")) Then
                Hint("所选文件夹里没有 level.dat，不是有效的存档", HintType.Red)
                Return
            End If
            Dim Dest = IO.Path.Combine(SaveFolder, IO.Path.GetFileName(Src))
            Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(Src, Dest, True)
            LoadList()
            Hint("存档已导入", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Saves] 导入存档失败")
            Hint("导入失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

#Region "拖放导入"

    Private Sub Page_DragOver(sender As Object, e As DragEventArgs)
        e.Effects = If(e.Data.GetDataPresent(DataFormats.FileDrop), DragDropEffects.Copy, DragDropEffects.None)
        e.Handled = True
    End Sub

    Private Sub Page_Drop(sender As Object, e As DragEventArgs)
        Try
            Dim Items = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
            If Items Is Nothing Then Return
            EnsureFolder()
            Dim Count = 0
            For Each Src In Items
                If Directory.Exists(Src) AndAlso File.Exists(IO.Path.Combine(Src, "level.dat")) Then
                    Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(Src, IO.Path.Combine(SaveFolder, IO.Path.GetFileName(Src)), True)
                    Count += 1
                End If
            Next
            If Count > 0 Then
                LoadList()
                Hint($"已导入 {Count} 个存档", HintType.Green)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[Saves] 拖放导入失败")
            Hint("导入失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

End Class
