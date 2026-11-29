Imports System.IO
Imports System.IO.Compression
Imports Microsoft.Win32
Imports Newtonsoft.Json.Linq

''' <summary>
''' 游戏实例资源包页：管理 resourcepacks 文件夹中的资源包，支持启用/禁用/导入/删除/搜索。
''' 资源包为 .zip 文件或文件夹；禁用时移入 resourcepacks\disabled\ 子目录。
''' </summary>
Public Class PageInstanceResourcePack
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False
    Private CurrentKeyword As String = ""

    Private ReadOnly Property PackFolder As String
        Get
            Return If(PageInstanceLeft.Instance Is Nothing, "", PageInstanceLeft.Instance.PathIndie & "resourcepacks\")
        End Get
    End Property

    Private ReadOnly Property DisabledFolder As String
        Get
            Return PackFolder & "disabled\"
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
            If Not Directory.Exists(PackFolder) Then Directory.CreateDirectory(PackFolder)
            If Not Directory.Exists(DisabledFolder) Then Directory.CreateDirectory(DisabledFolder)
        Catch ex As Exception
            Logger.Warn(ex, "[ResourcePack] 创建资源包目录失败")
        End Try
    End Sub

    Private Sub SearchBox_TextChanged(sender As Object, e As EventArgs) Handles SearchBox.TextChanged
        CurrentKeyword = If(SearchBox.Text, "").Trim()
        LoadList()
    End Sub

#End Region

#Region "列表加载"

    Private Sub LoadList()
        PanEnabled.Children.Clear()
        PanDisabled.Children.Clear()
        If PackFolder = "" Then Return

        Dim Enabled As New List(Of String)
        Dim Disabled As New List(Of String)
        Try
            For Each F In Directory.GetFiles(PackFolder, "*.zip")
                If MatchKeyword(F) Then Enabled.Add(F)
            Next
            For Each D In Directory.GetDirectories(PackFolder)
                If Not D.EndsWith("disabled", StringComparison.OrdinalIgnoreCase) AndAlso MatchKeyword(D) Then Enabled.Add(D)
            Next
            If Directory.Exists(DisabledFolder) Then
                For Each F In Directory.GetFiles(DisabledFolder, "*")
                    If MatchKeyword(F) Then Disabled.Add(F)
                Next
                For Each D In Directory.GetDirectories(DisabledFolder)
                    If MatchKeyword(D) Then Disabled.Add(D)
                Next
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[ResourcePack] 扫描资源包失败")
        End Try

        For Each P In Enabled
            PanEnabled.Children.Add(BuildItemCard(P, True))
        Next
        For Each P In Disabled
            PanDisabled.Children.Add(BuildItemCard(P, False))
        Next

        LabCount.Text = $"已启用 {Enabled.Count} 个，已禁用 {Disabled.Count} 个"
        Dim Total = Enabled.Count + Disabled.Count
        PanNoItem.Visibility = If(Total = 0 AndAlso CurrentKeyword = "", Visibility.Visible, Visibility.Collapsed)
        PanContent.Visibility = If(PanNoItem.Visibility = Visibility.Visible, Visibility.Collapsed, Visibility.Visible)
        CardDisabled.Visibility = If(Disabled.Count = 0, Visibility.Collapsed, Visibility.Visible)
    End Sub

    Private Function MatchKeyword(Path As String) As Boolean
        If String.IsNullOrEmpty(CurrentKeyword) Then Return True
        Return IO.Path.GetFileNameWithoutExtension(Path).IndexOf(CurrentKeyword, StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ''' <summary>构建单个资源包条目卡片。</summary>
    Private Function BuildItemCard(Path As String, IsEnabled As Boolean) As UIElement
        Dim IsDir = Directory.Exists(Path)
        Dim FileName = IO.Path.GetFileNameWithoutExtension(Path).TrimEnd("\"c)
        Dim Desc = GetPackDescription(Path)
        Dim SizeText = If(IsDir, "文件夹", GetFileSizeText(Path))

        Dim Card As New Border With {
            .Margin = New Thickness(0, 0, 0, 8), .CornerRadius = New CornerRadius(4),
            .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
            .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")), .Padding = New Thickness(14, 10, 10, 10),
            .Tag = Path
        }
        Dim G As New Grid
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

        Dim Left As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
        Left.Children.Add(New TextBlock With {.Text = FileName, .FontSize = 14, .FontWeight = FontWeights.Bold,
            .Foreground = New SolidColorBrush(New MyColor("#303030"))})
        If Not String.IsNullOrEmpty(Desc) Then
            Left.Children.Add(New TextBlock With {.Text = Desc, .FontSize = 11,
                .Foreground = New SolidColorBrush(New MyColor("#707070")), .Margin = New Thickness(0, 2, 0, 0),
                .TextTrimming = TextTrimming.CharacterEllipsis})
        End If
        Left.Children.Add(New TextBlock With {.Text = SizeText, .FontSize = 11,
            .Foreground = New SolidColorBrush(New MyColor("#909090")), .Margin = New Thickness(0, 2, 0, 0)})
        Grid.SetColumn(Left, 0)
        G.Children.Add(Left)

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

    ''' <summary>从 pack.mcmeta 读取资源包描述（支持 .zip 内和文件夹形式）。</summary>
    Private Function GetPackDescription(Path As String) As String
        Try
            Dim Json As String = Nothing
            If Directory.Exists(Path) Then
                Dim Meta = IO.Path.Combine(Path, "pack.mcmeta")
                If File.Exists(Meta) Then Json = File.ReadAllText(Meta)
            ElseIf File.Exists(Path) AndAlso Path.ToLower.EndsWith(".zip") Then
                Using Zip = ZipFile.OpenRead(Path)
                    For Each Entry In Zip.Entries
                        If Entry.FullName.Replace("\"c, "/"c).EndsWith("/pack.mcmeta") OrElse
                           Entry.FullName.Equals("pack.mcmeta", StringComparison.OrdinalIgnoreCase) Then
                            Using Reader As New StreamReader(Entry.Open())
                                Json = Reader.ReadToEnd()
                            End Using
                            Exit For
                        End If
                    Next
                End Using
            End If
            If Json Is Nothing Then Return ""
            Dim Obj = JObject.Parse(Json)
            Dim Desc = Obj("pack")?("description")
            If Desc Is Nothing Then Return ""
            If TypeOf Desc Is JValue Then Return Desc.ToString()
            '带 extra 的 JSON 文本组件
            If TypeOf Desc Is JObject Then
                Dim DObj = DirectCast(Desc, JObject)
                Dim Sb As New Text.StringBuilder(If(DObj("text")?.ToString, ""))
                Dim Extra = DObj("extra")
                If TypeOf Extra Is JArray Then
                    For Each Item In DirectCast(Extra, JArray)
                        Sb.Append(If(Item("text")?.ToString, Item.ToString()))
                    Next
                End If
                Return Sb.ToString()
            End If
            Return Desc.ToString()
        Catch
            Return ""
        End Try
    End Function

#End Region

#Region "操作"

    Private Sub SetEnabled(Path As String, Enabled As Boolean)
        Try
            EnsureFolders()
            Dim FileName = IO.Path.GetFileName(Path)
            Dim TargetPath = If(Enabled, PackFolder & FileName, DisabledFolder & FileName)
            If File.Exists(Path) Then
                File.Move(Path, TargetPath)
            ElseIf Directory.Exists(Path) Then
                Directory.Move(Path, TargetPath)
            End If
            LoadList()
            Hint(If(Enabled, "已启用资源包", "已禁用资源包"), HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[ResourcePack] 切换资源包状态失败")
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
            Hint("已将资源包移入回收站", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[ResourcePack] 删除资源包失败")
            Hint("删除失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnOpenFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpenFolder.Click, BtnOpenFolderTop.Click
        EnsureFolders()
        OpenExplorer(PackFolder)
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        LoadList()
    End Sub

    Private Sub BtnImport_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnImport.Click, BtnImportTop.Click
        Try
            EnsureFolders()
            Dim Dlg As New OpenFileDialog With {
                .Title = "导入资源包", .Filter = "资源包文件 (*.zip)|*.zip|所有文件 (*.*)|*.*", .Multiselect = True
            }
            If Dlg.ShowDialog() <> True Then Return
            Dim Count = 0
            For Each Src In Dlg.FileNames
                Dim Dest = PackFolder & IO.Path.GetFileName(Src)
                If File.Exists(Dest) Then
                    If MyMsgBox($"文件 {IO.Path.GetFileName(Src)} 已存在，是否覆盖？", "提示", "覆盖", "跳过") <> 1 Then Continue For
                End If
                File.Copy(Src, Dest, True)
                Count += 1
            Next
            LoadList()
            Hint($"已导入 {Count} 个资源包", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[ResourcePack] 导入资源包失败")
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
            Dim Files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
            If Files Is Nothing Then Return
            EnsureFolders()
            Dim Count = 0
            For Each Src In Files
                Dim Dest = PackFolder & IO.Path.GetFileName(Src)
                If File.Exists(Src) AndAlso Src.ToLower.EndsWith(".zip") Then
                    File.Copy(Src, Dest, True)
                    Count += 1
                ElseIf Directory.Exists(Src) Then
                    '资源包支持文件夹形式（解压后的资源包目录，需含 pack.mcmeta）
                    Microsoft.VisualBasic.FileIO.FileSystem.CopyDirectory(Src, Dest, True)
                    Count += 1
                End If
            Next
            If Count > 0 Then
                LoadList()
                Hint($"已导入 {Count} 个资源包", HintType.Green)
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[ResourcePack] 拖放导入失败")
            Hint("导入失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

End Class
