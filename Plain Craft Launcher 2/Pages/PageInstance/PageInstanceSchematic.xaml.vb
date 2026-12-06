Imports System.IO

''' <summary>
''' 【PCL TB】投影原理图页（CE 风格）：
''' - schematics 文件夹不存在 → 显示"该实例不可用投影原理图"空状态（下载投影模组 / 实例选择）
''' - 存在 → 列出 .litematic/.nbt/.schematic/.schem 投影文件，读取元数据详情
''' </summary>
Public Class PageInstanceSchematic
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False

    Private ReadOnly Property SchematicFolder As String
        Get
            Return If(PageInstanceLeft.Instance Is Nothing, "", PageInstanceLeft.Instance.PathIndie & "schematics\")
        End Get
    End Property

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        If PageInstanceLeft.Instance Is Nothing Then Return
        If Not IsLoadedOnce Then
            IsLoadedOnce = True
            RefreshList()
        End If
    End Sub

    Private Sub PageEnterRefresh() Handles Me.PageEnter
        If IsLoadedOnce Then RefreshList()
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If IsLoadedOnce Then RefreshList()
    End Sub

    Private Sub RefreshList()
        If Not Directory.Exists(SchematicFolder) Then
            'CE 风格：文件夹不存在 = 该实例不可用投影原理图
            PanSchematicEmpty.Visibility = Visibility.Visible
            PanContent.Visibility = Visibility.Collapsed
            Return
        End If
        PanSchematicEmpty.Visibility = Visibility.Collapsed
        PanContent.Visibility = Visibility.Visible
        PanList.Children.Clear()

        Dim Exts = {".litematic", ".nbt", ".schematic", ".schem"}
        Dim Files = Directory.GetFiles(SchematicFolder).Where(Function(f) Exts.Contains(IO.Path.GetExtension(f).ToLowerInvariant())).ToList()
        If Files.Count = 0 Then
            PanList.Children.Add(New TextBlock With {
                .Text = "schematics 文件夹里还没有投影文件。拖入投影文件，或点击「安装投影文件」导入。",
                .FontSize = 12, .Foreground = New SolidColorBrush(New MyColor("#909090")),
                .TextWrapping = TextWrapping.Wrap})
            Return
        End If

        For Each File As String In Files.OrderByDescending(Function(f) New IO.FileInfo(f).LastWriteTime)
            PanList.Children.Add(BuildItem(File))
        Next
    End Sub

    Private Function BuildItem(FileName As String) As FrameworkElement
        Dim Name = IO.Path.GetFileName(FileName)
        Dim Card As New Border With {
            .CornerRadius = New CornerRadius(6),
            .Margin = New Thickness(0, 0, 0, 8),
            .Padding = New Thickness(12, 10, 12, 10)
        }
        Card.SetResourceReference(Border.BackgroundProperty, "ColorBrush8")

        Dim Layout As New Grid
        Layout.RowDefinitions.Add(New RowDefinition With {.Height = GridLength.Auto})
        Layout.RowDefinitions.Add(New RowDefinition With {.Height = GridLength.Auto})

        Dim Title As New TextBlock With {.Text = Name, .FontSize = 14, .TextTrimming = TextTrimming.CharacterEllipsis}
        Title.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Layout.Children.Add(Title)

        Dim InfoText As New TextBlock With {.Text = "正在读取…", .FontSize = 11.5, .Margin = New Thickness(0, 4, 0, 0), .TextTrimming = TextTrimming.CharacterEllipsis}
        InfoText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray3")
        Grid.SetRow(InfoText, 1)
        Layout.Children.Add(InfoText)
        Card.Child = Layout

        '后台读取元数据
        RunInThread(
        Sub()
            Try
                Dim Info = ModSchematic.ReadInfo(FileName)
                Dim Parts As New List(Of String)
                If Info.SizeText <> "" Then Parts.Add("尺寸 " & Info.SizeText)
                If Info.RegionCount <> "" Then Parts.Add("区域 " & Info.RegionCount)
                If Info.TotalBlocks <> "" Then Parts.Add("方块 " & Info.TotalBlocks)
                If Info.FileSize <> "" Then Parts.Add(Info.FileSize)
                Dim Text = If(Parts.Count > 0, String.Join(" · ", Parts), "投影文件")
                Dim Target = InfoText
                RunInUi(Sub() Target.Text = Text)
            Catch ex As Exception
                Dim Target = InfoText
                RunInUi(Sub() Target.Text = "无法读取元数据（" & ex.Message & "）")
            End Try
        End Sub)
        Return Card
    End Function

#Region "按钮"

    Private Sub BtnSchematicDownloadMod_Click() Handles BtnSchematicDownloadMod.Click
        FrmMain.PageChange(FormMain.PageType.Download, FormMain.PageSubType.DownloadMod)
    End Sub

    Private Sub BtnSchematicVersionSelect_Click() Handles BtnSchematicVersionSelect.Click
        FrmMain.PageChange(FormMain.PageType.Launch)
        FrmMain.PageChange(FormMain.PageType.InstanceSelect)
    End Sub

    Private Sub BtnOpenFolder_Click() Handles BtnOpenFolder.Click
        Try
            Directory.CreateDirectory(SchematicFolder)
            OpenExplorer(SchematicFolder)
        Catch ex As Exception
            Logger.Error(ex, "打开投影文件夹失败")
            Hint("打开投影文件夹失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnRefresh_Click() Handles BtnRefresh.Click
        RefreshList()
    End Sub

    Private Sub BtnInstall_Click() Handles BtnInstall.Click
        Try
            Directory.CreateDirectory(SchematicFolder)
            Dim Files = Dialogs.SelectFile("选择要安装的投影原理图", True, SchematicFolder,
                                           {({"litematic", "nbt", "schematic", "schem"}, "投影原理图文件")})
            If Files Is Nothing OrElse Not Files.Any() Then Return
            For Each Src In Files
                If Not IO.File.Exists(Src) Then Continue For
                Dim Dest = SchematicFolder & IO.Path.GetFileName(Src)
                If IO.File.Exists(Dest) Then Dest = SchematicFolder & IO.Path.GetFileNameWithoutExtension(Src) & "_" & Date.Now.ToString("yyyyMMddHHmmss") & IO.Path.GetExtension(Src)
                IO.File.Copy(Src, Dest)
            Next
            Hint($"已安装 {Files.Count} 个投影原理图", HintType.Green)
            RefreshList()
        Catch ex As Exception
            Logger.Error(ex, "安装投影原理图失败")
            Hint("安装投影原理图失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub Page_DragOver(sender As Object, e As DragEventArgs)
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effects = DragDropEffects.Copy Else e.Effects = DragDropEffects.None
        e.Handled = True
    End Sub

    Private Sub Page_Drop(sender As Object, e As DragEventArgs)
        If Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return
        e.Handled = True
        Dim Files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If Files Is Nothing Then Return
        Try
            Directory.CreateDirectory(SchematicFolder)
            For Each Src In Files
                If Not IO.File.Exists(Src) Then Continue For
                IO.File.Copy(Src, SchematicFolder & IO.Path.GetFileName(Src), True)
            Next
            Hint("已导入投影原理图", HintType.Green)
            RefreshList()
        Catch ex As Exception
            Logger.Error(ex, "导入投影原理图失败")
            Hint("导入失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

End Class
