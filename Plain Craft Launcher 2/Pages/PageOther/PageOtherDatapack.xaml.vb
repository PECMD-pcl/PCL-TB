Imports System.IO
Imports Microsoft.Win32

''' <summary>
''' 存档数据包（Datapack）管理页：选择存档后管理其 datapacks 文件夹，
''' 支持启用/禁用（加 .disabled 后缀）、导入、删除。移植自 PCL CE 的 PageInstanceSavesDatapack（务实简化版）。
''' </summary>
Public Class PageOtherDatapack
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False
    Private ReadOnly Property SaveFolder As String
        Get
            Return If(PageInstanceLeft.Instance Is Nothing, "", PageInstanceLeft.Instance.PathIndie & "saves\")
        End Get
    End Property

    Private ReadOnly Property CurrentSavePath As String
        Get
            If ComboSaves.SelectedItem Is Nothing Then Return ""
            Dim Item = TryCast(ComboSaves.SelectedItem, MyComboBoxItem)
            Return If(Item Is Nothing, "", If(Item.Tag Is Nothing, "", DirectCast(Item.Tag, String)))
        End Get
    End Property

    Private ReadOnly Property DatapacksFolder As String
        Get
            Return If(CurrentSavePath = "", "", IO.Path.Combine(CurrentSavePath, "datapacks\"))
        End Get
    End Property

#Region "加载"

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        LoadSaves()
        IsLoadedOnce = True
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If Not IsLoadedOnce Then Return
        LoadSaves()
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        LoadSaves()
    End Sub

    ''' <summary>加载存档列表（显示名 → 路径）。</summary>
    Private Sub LoadSaves()
        ComboSaves.Items.Clear()
        If SaveFolder = "" OrElse Not Directory.Exists(SaveFolder) Then
            PanPacks.Children.Clear()
            Return
        End If
        Dim SelectedPath = CurrentSavePath
        For Each D In Directory.GetDirectories(SaveFolder)
            If Not File.Exists(IO.Path.Combine(D, "level.dat")) Then Continue For
            ComboSaves.Items.Add(New MyComboBoxItem With {.Content = IO.Path.GetFileName(D), .Tag = D})
        Next
        If ComboSaves.Items.Count > 0 Then
            '恢复上次选择
            If SelectedPath <> "" Then
                For Each it In ComboSaves.Items
                    Dim Cb = TryCast(it, MyComboBoxItem)
                    If Cb IsNot Nothing AndAlso Cb.Tag IsNot Nothing AndAlso DirectCast(Cb.Tag, String) = SelectedPath Then
                        ComboSaves.SelectedItem = it : Exit For
                    End If
                Next
            End If
            If ComboSaves.SelectedIndex < 0 Then ComboSaves.SelectedIndex = 0
            RefreshComboContent()
            LoadPacks()
        Else
            PanPacks.Children.Clear()
            PanPacks.Children.Add(New TextBlock With {.Text = "没有找到存档。", .FontSize = 12,
                .Foreground = New SolidColorBrush(New MyColor("#909090"))})
        End If
    End Sub

    Private Sub ComboSaves_SelectionChanged(sender As Object, e As SelectionChangedEventArgs)
        RefreshComboContent()
        If IsLoadedOnce Then LoadPacks()
    End Sub

    ''' <summary>MyComboBox 需手动同步 ContentPresenter，否则选中项文字不会显示。</summary>
    Private Sub RefreshComboContent()
        If ComboSaves.ContentPresenter Is Nothing OrElse ComboSaves.SelectedItem Is Nothing Then Return
        Dim Item = TryCast(ComboSaves.SelectedItem, MyComboBoxItem)
        If Item IsNot Nothing Then ComboSaves.ContentPresenter.Content = Item.Content
    End Sub

#End Region

#Region "数据包列表"

    Private Sub LoadPacks()
        PanPacks.Children.Clear()
        If DatapacksFolder = "" OrElse Not Directory.Exists(DatapacksFolder) Then
            PanPacks.Children.Add(New TextBlock With {.Text = "该存档没有 datapacks 文件夹", .FontSize = 12,
                .Foreground = New SolidColorBrush(New MyColor("#909090"))})
            Return
        End If

        Dim Items As New List(Of KeyValuePair(Of String, Boolean)) '路径 → 是否启用
        For Each F In Directory.GetFiles(DatapacksFolder, "*.zip")
            Items.Add(New KeyValuePair(Of String, Boolean)(F, True))
        Next
        For Each F In Directory.GetFiles(DatapacksFolder, "*.disabled")
            Items.Add(New KeyValuePair(Of String, Boolean)(F, False))
        Next
        For Each D In Directory.GetDirectories(DatapacksFolder)
            If D.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) Then Continue For
            Items.Add(New KeyValuePair(Of String, Boolean)(D, True))
        Next
        For Each D In Directory.GetDirectories(DatapacksFolder, "*.disabled")
            Items.Add(New KeyValuePair(Of String, Boolean)(D, False))
        Next

        If Items.Count = 0 Then
            PanPacks.Children.Add(New TextBlock With {.Text = "该存档还没有数据包。点「导入数据包」添加。", .FontSize = 12,
                .Foreground = New SolidColorBrush(New MyColor("#909090"))})
            Return
        End If

        For Each Item In Items
            Dim Path = Item.Key
            Dim Enabled = Item.Value
            Dim Name = IO.Path.GetFileName(Path)
            If Not Enabled Then Name = Name.Replace(".disabled", "")
            Dim IsDir = Directory.Exists(Path)

            Dim Card As New Border With {
                .Margin = New Thickness(0, 0, 0, 8), .CornerRadius = New CornerRadius(4),
                .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
                .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")), .Padding = New Thickness(14, 10, 10, 10)
            }
            Dim G As New Grid
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim Left As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
            Left.Children.Add(New TextBlock With {.Text = Name, .FontSize = 13, .FontWeight = FontWeights.Bold,
                .Foreground = New SolidColorBrush(New MyColor("#303030"))})
            Left.Children.Add(New TextBlock With {.Text = If(IsDir, "文件夹", "ZIP") & If(Enabled, "　|　已启用", "　|　已禁用"),
                .FontSize = 11, .Margin = New Thickness(0, 2, 0, 0),
                .Foreground = New SolidColorBrush(New MyColor("#909090"))})
            Grid.SetColumn(Left, 0)
            G.Children.Add(Left)
            Dim BtnCol As New StackPanel With {.Orientation = Orientation.Horizontal, .VerticalAlignment = VerticalAlignment.Center}
            BtnCol.Children.Add(BuildSmallButton(If(Enabled, "禁用", "启用"), Sub() TogglePack(Path, Enabled)))
            BtnCol.Children.Add(BuildSmallButton("删除", Sub() DeletePack(Path)))
            Grid.SetColumn(BtnCol, 1)
            G.Children.Add(BtnCol)
            Card.Child = G
            PanPacks.Children.Add(Card)
        Next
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

    Private Sub TogglePack(Path As String, Enabled As Boolean)
        Try
            Dim Target = If(Enabled, Path & ".disabled", Path.Replace(".disabled", ""))
            If File.Exists(Path) Then
                File.Move(Path, Target)
            ElseIf Directory.Exists(Path) Then
                Directory.Move(Path, Target)
            End If
            LoadPacks()
            Hint(If(Enabled, "已禁用数据包", "已启用数据包"), HintType.Green)
        Catch ex As Exception
            Hint("操作失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub DeletePack(Path As String)
        If MyMsgBox($"确定删除数据包「{IO.Path.GetFileName(Path)}」？将移入回收站。", "删除数据包", "删除", "取消") <> 1 Then Return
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
            LoadPacks()
            Hint("已移入回收站", HintType.Green)
        Catch ex As Exception
            Hint("删除失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnImport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImport.Click
        If CurrentSavePath = "" Then Hint("请先选择存档", HintType.Blue) : Return
        Try
            If Not Directory.Exists(DatapacksFolder) Then Directory.CreateDirectory(DatapacksFolder)
            Dim Dlg As New OpenFileDialog With {.Title = "导入数据包", .Filter = "数据包 (*.zip)|*.zip", .Multiselect = True}
            If Dlg.ShowDialog() <> True Then Return
            Dim Count = 0
            For Each Src In Dlg.FileNames
                File.Copy(Src, IO.Path.Combine(DatapacksFolder, IO.Path.GetFileName(Src)), True)
                Count += 1
            Next
            LoadPacks()
            Hint($"已导入 {Count} 个数据包", HintType.Green)
        Catch ex As Exception
            Hint("导入失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnOpenFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpenFolder.Click
        If DatapacksFolder = "" Then Hint("请先选择存档", HintType.Blue) : Return
        Try
            If Directory.Exists(DatapacksFolder) Then OpenExplorer(DatapacksFolder) Else Hint("该存档没有 datapacks 文件夹", HintType.Blue)
        Catch ex As Exception
            Hint("打开失败", HintType.Red)
        End Try
    End Sub

#End Region

End Class
