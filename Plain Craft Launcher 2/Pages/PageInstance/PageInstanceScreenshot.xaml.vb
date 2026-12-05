Imports System.IO

''' <summary>
''' 游戏实例截图页：扫描该版本目录下的 screenshots 文件夹，展示缩略图，可打开/删除/复制到剪贴板。
''' 对齐 PCL CE 2.15.1 的 PageInstanceScreenshot 功能。
''' </summary>
Public Class PageInstanceScreenshot
    Implements IRefreshable

    Private ReadOnly AllowedSuffix As String() = {"*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp", "*.tiff"}
    Private FileList As New List(Of String)
    Private ScreenshotPath As String = ""
    Private IsLoadedOnce As Boolean = False
    Private AppendLock As Boolean = False
    Private Offset As Integer = 0
    Private LastLoadTick As Long = 0

#Region "加载与刷新"

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        If PageInstanceLeft.Instance Is Nothing Then Return
        ScreenshotPath = PageInstanceLeft.Instance.PathIndie & "screenshots\"
        If Not Directory.Exists(ScreenshotPath) Then
            Try : Directory.CreateDirectory(ScreenshotPath) : Catch : End Try
        End If
        LoadFileList()
        If IsLoadedOnce Then Return
        IsLoadedOnce = True
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If Not IsLoadedOnce Then Return
        PanBack.ScrollToHome()
        LoadFileList()
    End Sub

    Private Sub LoadFileList()
        '【PCL TB】首屏 Loaded 与紧随的 Refresh 会在同一帧内重复调用，300ms 内跳过重复扫描
        Dim NowTick As Integer = Environment.TickCount
        If NowTick - LastLoadTick < 300 AndAlso LastLoadTick > 0 Then Return
        LastLoadTick = NowTick
        Logger.Info("[Screenshot] 刷新截图文件")
        FileList.Clear()
        If Directory.Exists(ScreenshotPath) Then
            For Each Suffix In AllowedSuffix
                Try
                    FileList.AddRange(Directory.EnumerateFiles(ScreenshotPath, Suffix, SearchOption.TopDirectoryOnly))
                Catch ex As Exception
                    Logger.Warn(ex, "[Screenshot] 扫描截图失败 " & Suffix)
                End Try
            Next
        End If
        '按创建时间倒序
        FileList = FileList.OrderByDescending(Function(f)
                                                  Try : Return New FileInfo(f).CreationTime : Catch : Return Date.MinValue : End Try
                                              End Function).ToList()
        PanList.Children.Clear()
        Offset = 0
        RefreshTip()
        Logger.Info($"[Screenshot] 共发现 {FileList.Count} 个截图文件")
        If FileList.Count = 0 Then Return
        AppendCards(20, 0)
    End Sub

    Private Sub RefreshTip()
        If FileList.Count = 0 Then
            PanNoPic.Visibility = Visibility.Visible
            PanContent.Visibility = Visibility.Collapsed
        Else
            PanNoPic.Visibility = Visibility.Collapsed
            PanContent.Visibility = Visibility.Visible
            LabCount.Text = $"共 {FileList.Count} 张"
        End If
    End Sub

#End Region

#Region "列表构建"

    Private Sub AppendCards(Optional Count As Integer = 20, Optional PageIndex As Integer = -1)
        If AppendLock Then Return
        AppendLock = True
        Try
            If PageIndex < 0 Then
                If Offset * Count > FileList.Count Then Return
                PageIndex = Offset
                Offset += 1
            Else
                Offset = PageIndex
            End If
            If Count * PageIndex > FileList.Count Then Return
            For j = Count * PageIndex To Math.Min(Count * (PageIndex + 1) - 1, FileList.Count - 1)
                Dim Path = FileList(j)
                Try
                    If Not File.Exists(Path) Then Continue For
                    If (File.GetAttributes(Path) And FileAttributes.Hidden) <> 0 Then Continue For
                    If New FileInfo(Path).Length = 0 Then Continue For
                    PanList.Children.Add(BuildCard(Path))
                Catch ex As Exception
                    Logger.Warn(ex, $"[Screenshot] 创建 {Path} 预览失败")
                End Try
            Next
        Finally
            AppendLock = False
        End Try
    End Sub

    ''' <summary>构建一张截图卡片：缩略图 + 打开/删除/复制按钮。</summary>
    Private Function BuildCard(Path As String) As UIElement
        Dim Card As New Border With {
            .Width = 210, .Margin = New Thickness(7), .CornerRadius = New CornerRadius(4),
            .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
            .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")), .Padding = New Thickness(0),
            .Tag = Path, .ToolTip = Path.Replace(ScreenshotPath, "")
        }
        Dim Root As New StackPanel
        '缩略图
        Dim Img As New Image With {.Height = 120, .Stretch = Stretch.Uniform, .Cursor = Cursors.Hand}
        Try
            Dim BI As New BitmapImage()
            BI.BeginInit()
            BI.DecodePixelHeight = 240
            BI.DecodePixelWidth = 420
            BI.CacheOption = BitmapCacheOption.OnLoad
            Using FS As New FileStream(Path, FileMode.Open, FileAccess.Read)
                BI.StreamSource = FS
                BI.EndInit()
                BI.Freeze()
            End Using
            Img.Source = BI
        Catch ex As Exception
            Logger.Warn(ex, "[Screenshot] 缩略图加载失败 " & Path)
        End Try
        AddHandler Img.MouseLeftButtonUp, Sub(sender, e) OpenImage(Path)
        Root.Children.Add(Img)
        '按钮行
        Dim Bar As New StackPanel With {.Orientation = Orientation.Horizontal, .HorizontalAlignment = HorizontalAlignment.Center, .Margin = New Thickness(3, 5, 3, 8)}
        Bar.Children.Add(BuildSmallButton("打开", Path, AddressOf BtnOpen_Click))
        Bar.Children.Add(BuildSmallButton("删除", Path, AddressOf BtnDelete_Click))
        Bar.Children.Add(BuildSmallButton("复制", Path, AddressOf BtnCopy_Click))
        Root.Children.Add(Bar)
        Card.Child = Root
        Return Card
    End Function

    Private Function BuildSmallButton(Text As String, Path As String, Handler As MouseButtonEventHandler) As UIElement
        '用 Border + TextBlock 模拟 PCL 风格小按钮，避免系统默认 Button 的灰底方角
        Dim Btn As New Border With {
            .Tag = Path, .Cursor = Cursors.Hand, .CornerRadius = New CornerRadius(3),
            .Background = New SolidColorBrush(New MyColor("#EDF4FF")),
            .Padding = New Thickness(9, 3, 9, 3), .Margin = New Thickness(4, 0, 4, 0)
        }
        Dim Tb As New TextBlock With {.Text = Text, .FontSize = 12, .Foreground = New SolidColorBrush(New MyColor("#2D7DE0"))}
        Btn.Child = Tb
        AddHandler Btn.MouseLeftButtonUp, Handler
        Return Btn
    End Function

#End Region

#Region "按钮操作"

    Private Sub BtnOpenFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpenFolder.Click, BtnOpenFolderTop.Click
        If Not Directory.Exists(ScreenshotPath) Then
            Try : Directory.CreateDirectory(ScreenshotPath) : Catch : End Try
        End If
        OpenExplorer(ScreenshotPath)
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        LoadFileList()
    End Sub

    Private Sub OpenImage(Path As String)
        Try
            If File.Exists(Path) Then Process.Start(New ProcessStartInfo(Path) With {.UseShellExecute = True})
        Catch ex As Exception
            Logger.Warn(ex, "[Screenshot] 打开图片失败 " & Path)
            Hint("打开截图失败", HintType.Red)
        End Try
    End Sub

    Private Sub BtnOpen_Click(sender As Object, e As MouseButtonEventArgs)
        Dim Path = TryCast(sender, Border)?.Tag?.ToString
        If Path IsNot Nothing Then OpenImage(Path)
    End Sub

    Private Sub BtnDelete_Click(sender As Object, e As MouseButtonEventArgs)
        Dim Path = TryCast(sender, Border)?.Tag?.ToString
        If Path Is Nothing OrElse Not File.Exists(Path) Then Return
        Try
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(Path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
            '移除对应 UI
            For Each Item In PanList.Children.OfType(Of Border).ToList()
                If Item.Tag IsNot Nothing AndAlso Item.Tag.ToString = Path Then
                    PanList.Children.Remove(Item)
                    Exit For
                End If
            Next
            FileList.Remove(Path)
            RefreshTip()
            Hint("已将截图移入回收站", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Screenshot] 删除截图失败 " & Path)
            Hint("删除截图失败", HintType.Red)
        End Try
    End Sub

    Private Sub BtnCopy_Click(sender As Object, e As MouseButtonEventArgs)
        Dim Path = TryCast(sender, Border)?.Tag?.ToString
        If Path Is Nothing OrElse Not File.Exists(Path) Then
            Hint("截图文件不存在", HintType.Red)
            Return
        End If
        For i = 1 To 5
            Try
                Clipboard.SetImage(New BitmapImage(New Uri(Path)))
                Hint("已复制截图到剪贴板", HintType.Green)
                Return
            Catch ex As Exception
                Threading.Thread.Sleep(50)
            End Try
        Next
        Hint("复制截图失败", HintType.Red)
    End Sub

Private Sub PanBack_ScrollChanged(sender As Object, e As ScrollChangedEventArgs) Handles PanBack.ScrollChanged
        If FileList.Count > 0 AndAlso Not AppendLock AndAlso PanBack.VerticalOffset + PanBack.ViewportHeight >= PanBack.ExtentHeight - 5 Then
            AppendCards()
        End If
    End Sub

#End Region

End Class
