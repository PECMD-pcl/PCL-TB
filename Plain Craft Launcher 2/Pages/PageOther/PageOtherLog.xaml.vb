Imports System.IO
Imports System.IO.Compression
Imports Microsoft.Win32

''' <summary>
''' 启动器日志页：列出全部启动器日志（Log1.txt 等轮转文件），标记当前日志，
''' 单个打开、一键打包 zip 导出。移植自 PCL CE 2.15.1 的 PageSetupLog。
''' </summary>
Public Class PageOtherLog
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False
    Private ReadOnly Property LogFolder As String
        Get
            Return Paths.BaseThenName
        End Get
    End Property

#Region "加载"

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        LoadList()
        IsLoadedOnce = True
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If Not IsLoadedOnce Then Return
        LoadList()
    End Sub

    Private Sub BtnRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefresh.Click
        LoadList()
    End Sub

    Private Sub LoadList()
        PanLogs.Children.Clear()
        If Not Directory.Exists(LogFolder) Then
            PanLogs.Children.Add(New TextBlock With {.Text = "暂无日志文件", .FontSize = 12,
                .Foreground = New SolidColorBrush(New MyColor("#909090"))})
            Return
        End If

        Dim Files = Directory.GetFiles(LogFolder, "Log*.txt").OrderByDescending(Function(f) File.GetLastWriteTime(f)).ToList()
        For Each F In Files
            Dim FI As New FileInfo(F)
            Dim IsCurrent = FI.Name.Equals("Log1.txt", StringComparison.OrdinalIgnoreCase)
            Dim Card As New Border With {
                .Margin = New Thickness(0, 0, 0, 8), .CornerRadius = New CornerRadius(4),
                .Background = New SolidColorBrush(Colors.White), .BorderThickness = New Thickness(1),
                .BorderBrush = New SolidColorBrush(New MyColor("#E0E0E0")), .Padding = New Thickness(14, 10, 10, 10)
            }
            Dim G As New Grid
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            G.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            Dim Left As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
            Left.Children.Add(New TextBlock With {.Text = FI.Name & If(IsCurrent, "（当前）", ""), .FontSize = 13,
                .FontWeight = FontWeights.Bold, .Foreground = New SolidColorBrush(New MyColor("#303030"))})
            Left.Children.Add(New TextBlock With {.Text = $"{GetSizeText(FI.Length)}　|　修改于 {FI.LastWriteTime:yyyy-MM-dd HH:mm:ss}", .FontSize = 11,
                .Foreground = New SolidColorBrush(New MyColor("#909090")), .Margin = New Thickness(0, 2, 0, 0)})
            Grid.SetColumn(Left, 0)
            G.Children.Add(Left)
            Dim BtnCol As New StackPanel With {.Orientation = Orientation.Horizontal, .VerticalAlignment = VerticalAlignment.Center}
            BtnCol.Children.Add(BuildSmallButton("打开", Sub() OpenInExplorer(F)))
            BtnCol.Children.Add(BuildSmallButton("导出", Sub() ExportSingle(F)))
            Grid.SetColumn(BtnCol, 1)
            G.Children.Add(BtnCol)
            Card.Child = G
            PanLogs.Children.Add(Card)
        Next
        If Files.Count = 0 Then
            PanLogs.Children.Add(New TextBlock With {.Text = "暂无日志文件", .FontSize = 12,
                .Foreground = New SolidColorBrush(New MyColor("#909090"))})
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

    Private Function GetSizeText(Len As Long) As String
        If Len < 1024 Then Return Len & " B"
        If Len < 1048576 Then Return (Len / 1024).ToString("0.#") & " KB"
        Return (Len / 1048576).ToString("0.#") & " MB"
    End Function

#End Region

#Region "操作"

    Private Sub OpenInExplorer(Path As String)
        Try
            If File.Exists(Path) Then OpenExplorer("/select,""" & Path & """")
        Catch ex As Exception
            Hint("打开失败", HintType.Red)
        End Try
    End Sub

    Private Sub BtnOpenFolder_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnOpenFolder.Click
        Try
            If Directory.Exists(LogFolder) Then OpenExplorer(LogFolder) Else Hint("日志文件夹不存在", HintType.Yellow)
        Catch ex As Exception
            Hint("打开失败", HintType.Red)
        End Try
    End Sub

    Private Sub ExportSingle(Src As String)
        Try
            Dim Dlg As New SaveFileDialog With {
                .Title = "导出日志", .Filter = "文本文件 (*.txt)|*.txt",
                .FileName = $"PCLTB_{IO.Path.GetFileName(Src)}_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            }
            If Dlg.ShowDialog() <> True Then Return
            File.Copy(Src, Dlg.FileName, True)
            Hint("日志已导出", HintType.Green)
        Catch ex As Exception
            Hint("导出失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub BtnExportAll_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnExportAll.Click
        If Not Directory.Exists(LogFolder) Then Hint("日志文件夹不存在", HintType.Yellow) : Return
        Dim Files = Directory.GetFiles(LogFolder, "Log*.txt")
        If Files.Length = 0 Then Hint("暂无日志文件", HintType.Yellow) : Return
        Try
            Dim Dlg As New SaveFileDialog With {
                .Title = "导出全部日志", .Filter = "ZIP 压缩包 (*.zip)|*.zip",
                .FileName = $"PCLTB_Logs_{DateTime.Now:yyyyMMdd_HHmmss}.zip"
            }
            If Dlg.ShowDialog() <> True Then Return
            Using Zip = ZipFile.Open(Dlg.FileName, ZipArchiveMode.Create)
                For Each F In Files
                    Zip.CreateEntryFromFile(F, IO.Path.GetFileName(F))
                Next
            End Using
            Hint($"已导出 {Files.Length} 个日志文件", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "[Log] 导出日志失败")
            Hint("导出失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

#End Region

End Class
