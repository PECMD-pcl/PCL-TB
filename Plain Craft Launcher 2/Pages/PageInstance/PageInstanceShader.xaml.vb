Imports System.IO
Imports Microsoft.Win32

''' <summary>
''' 游戏实例光影包页：管理 shaderpacks 文件夹中的光影包，支持启用/禁用/导入/删除。
''' 光影包为 .zip 文件或文件夹；禁用时移入 shaderpacks\disabled\ 子目录。
''' </summary>
Public Class PageInstanceShader
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False

    Private ReadOnly Property ShaderFolder As String
        Get
            Return If(PageInstanceLeft.Instance Is Nothing, "", PageInstanceLeft.Instance.PathIndie & "shaderpacks\")
        End Get
    End Property

    Private ReadOnly Property DisabledFolder As String
        Get
            Return ShaderFolder & "disabled\"
        End Get
    End Property

#Region "加载"

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If PageInstanceLeft.Instance Is Nothing Then Return
        EnsureFolders()
        LoadList()
        IsLoadedOnce = True
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If Not IsLoadedOnce Then Return
        EnsureFolders()
        LoadList()
    End Sub

    Private Sub EnsureFolders()
        Try
            If Not Directory.Exists(ShaderFolder) Then Directory.CreateDirectory(ShaderFolder)
            If Not Directory.Exists(DisabledFolder) Then Directory.CreateDirectory(DisabledFolder)
        Catch ex As Exception
            Logger.Warn(ex, "[Shader] 创建光影包目录失败")
        End Try
    End Sub

#End Region

#Region "列表加载"

    Private Sub LoadList()
        PanEnabled.Children.Clear()
        PanDisabled.Children.Clear()
        If ShaderFolder = "" Then Return

        Dim Enabled As New List(Of String)
        Dim Disabled As New List(Of String)
        Try
            '已启用：shaderpacks 下的 .zip 文件和文件夹（排除 disabled）
            For Each F In Directory.GetFiles(ShaderFolder, "*.zip")
                Enabled.Add(F)
            Next
            For Each D In Directory.GetDirectories(ShaderFolder)
                If Not D.EndsWith("disabled", StringComparison.OrdinalIgnoreCase) Then Enabled.Add(D)
            Next
            '已禁用：disabled 子目录
            If Directory.Exists(DisabledFolder) Then
                Disabled.AddRange(Directory.GetFiles(DisabledFolder, "*"))
                Disabled.AddRange(Directory.GetDirectories(DisabledFolder))
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[Shader] 扫描光影包失败")
        End Try

        For Each P In Enabled
            PanEnabled.Children.Add(BuildItemCard(P, True))
        Next
        For Each P In Disabled
            PanDisabled.Children.Add(BuildItemCard(P, False))
        Next

        LabCount.Text = $"已启用 {Enabled.Count} 个，已禁用 {Disabled.Count} 个"
        PanNoItem.Visibility = If(Enabled.Count + Disabled.Count = 0, Visibility.Visible, Visibility.Collapsed)
        PanContent.Visibility = If(Enabled.Count + Disabled.Count = 0, Visibility.Collapsed, Visibility.Visible)
        CardDisabled.Visibility = If(Disabled.Count = 0, Visibility.Collapsed, Visibility.Visible)
    End Sub

    ''' <summary>构建单个光影包条目卡片。</summary>
    Private Function BuildItemCard(Path As String, IsEnabled As Boolean) As UIElement
        Dim IsDir = Directory.Exists(Path)
        Dim SizeText = If(IsDir, "文件夹", GetFileSizeText(Path))
        Dim FileName = IO.Path.GetFileNameWithoutExtension(Path).TrimEnd("\"c)

        Dim Card As New Border With {
            .Margin = New Thickness(0, 0, 0, 8), .CornerRadius = New CornerRadius(4),
            .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
            .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")), .Padding = New Thickness(14, 10, 10, 10),
            .Tag = Path
        }
        Dim G As New Grid
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        '左侧：名称 + 大小 + 状态
        Dim Left As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
        Left.Children.Add(New TextBlock With {.Text = FileName, .FontSize = 14, .FontWeight = FontWeights.Bold,
            .Foreground = New SolidColorBrush(New MyColor("#303030"))})
        Dim Info As New TextBlock With {.Text = SizeText, .FontSize = 11,
            .Foreground = New SolidColorBrush(New MyColor("#909090")), .Margin = New Thickness(0, 2, 0, 0)}
        Left.Children.Add(Info)
        Dim StatusTb As New TextBlock With {.Text = If(IsEnabled, "已启用", "已禁用"), .FontSize = 11,
            .Foreground = New SolidColorBrush(New MyColor(If(IsEnabled, "#2E7D32", "#B71C1C"))), .Margin = New Thickness(0, 2, 0, 0)}
        Left.Children.Add(StatusTb)
        Grid.SetColumn(Left, 0)
        G.Children.Add(Left)

        '右侧：操作按钮
        Dim BtnCol As New StackPanel With {.Orientation = Orientation.Horizontal, .VerticalAlignment = VerticalAlignment.Center}
        If IsEnabled Then
            BtnCol.Children.Add(BuildSmallButton("禁用", Sub() SetEnabled(Path, False)))
        Else
            BtnCol.Children.Add(BuildSmallButton("启用", Sub() SetEnabled(Path, True)))
        End If
        BtnCol.Children.Add(BuildSmallButton("打开", Sub() OpenInExplorer(Path)))
        BtnCol.Children.Add(BuildSmallButton("删除", Sub() DeleteItem(Path)))
        Grid.SetColumn(BtnCol, 1)
        G.Children.Add(BtnCol)

        Card.Child = G
        Return Card
    End Function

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

    Private Function GetFileSizeText(Path As String) As String
        Try
            Dim FI As New FileInfo(Path)
            If FI.Length < 1024 Then Return FI.Length & " B"
            If FI.Length < 1048576 Then Return (FI.Length / 1024).ToString("0.#") & " KB"
            Return (FI.Length / 1048576).ToString("0.#") & " MB"
        Catch
            Return ""
        End Try
    End Function

#End Region

#Region "操作"

    ''' <summary>启用/禁用：在 shaderpacks 和 disabled 之间移动。</summary>
    Private Sub SetEnabled(Path As String, Enabled As Boolean)
        Try
            EnsureFolders()
            Dim FileName = IO.Path.GetFileName(Path)
            Dim TargetPath = If(Enabled, ShaderFolder & FileName, DisabledFolder & FileName)
            If File.Exists(Path) Then
                File.Move(Path, TargetPath)
            ElseIf Directory.Exists(Path) Then
                Directory.Move(Path, TargetPath)
            End If
            LoadList()
            Hint(If(Enabled, "已启用光影包", "已禁用光影包"), HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Shader] 切换光影包状态失败")
            Hint("操作失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub OpenInExplorer(Path As String)
        Try
            If File.Exists(Path) Then
                OpenExplorer("/select,""" & Path & """")
            ElseIf Directory.Exists(Path) Then
                OpenExplorer(Path)
            End If
        Catch ex As Exception
            Hint("打开文件夹失败", HintType.Red)
        End Try
    End Sub

    Private Sub DeleteItem(Path As String)
        Try
            If File.Exists(Path) Then
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(Path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
            ElseIf Directory.Exists(Path) Then
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(Path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
            End If
            LoadList()
            Hint("已将光影包移入回收站", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Shader] 删除光影包失败")
            Hint("删除失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnOpenFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpenFolder.Click, BtnOpenFolderTop.Click
        EnsureFolders()
        OpenExplorer(ShaderFolder)
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        LoadList()
    End Sub

    Private Sub BtnImport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImport.Click, BtnImportTop.Click
        Try
            EnsureFolders()
            Dim Dlg As New OpenFileDialog With {
                .Title = "导入光影包",
                .Filter = "光影包文件 (*.zip)|*.zip|所有文件 (*.*)|*.*",
                .Multiselect = True
            }
            If Dlg.ShowDialog() <> True Then Return
            Dim Count = 0
            For Each Src In Dlg.FileNames
                Dim Dest = ShaderFolder & IO.Path.GetFileName(Src)
                If File.Exists(Dest) Then
                    If MyMsgBox($"文件 {IO.Path.GetFileName(Src)} 已存在，是否覆盖？", "提示", "覆盖", "跳过") <> 1 Then Continue For
                End If
                File.Copy(Src, Dest, True)
                Count += 1
            Next
            LoadList()
            Hint($"已导入 {Count} 个光影包", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Shader] 导入光影包失败")
            Hint("导入失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

#Region "拖放导入"

    Private Sub Page_DragOver(sender As Object, e As DragEventArgs)
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then
            e.Effects = DragDropEffects.Copy
        Else
            e.Effects = DragDropEffects.None
        End If
        e.Handled = True
    End Sub

    Private Sub Page_Drop(sender As Object, e As DragEventArgs)
        Try
            Dim Files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
            If Files Is Nothing Then Return
            EnsureFolders()
            Dim Count = 0
            For Each Src In Files
                Dim Dest = ShaderFolder & IO.Path.GetFileName(Src)
                If File.Exists(Src) Then
                    File.Copy(Src, Dest, True)
                    Count += 1
                ElseIf Directory.Exists(Src) Then
                    '光影包支持文件夹形式（如 Iris Shaders 解压目录）
                    Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(Src, Dest, True)
                    Count += 1
                End If
            Next
            If Count > 0 Then
                LoadList()
                Hint($"已导入 {Count} 个光影包", HintType.Green)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[Shader] 拖放导入失败")
            Hint("导入失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

End Class
