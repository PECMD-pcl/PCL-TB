Imports System.Collections.Generic

''' <summary>
''' 【PCL TB】收藏夹页：展示用户收藏的社区资源。
''' 收藏以「平台:ID」存于设置中，本页按平台分组批量联网加载工程详情。
''' </summary>
Public Class PageDownloadFavorite
    Implements IRefreshable

    Private IsLoadedOnce As Boolean = False

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        LoadList()
        IsLoadedOnce = True
    End Sub

    Public Sub Refresh() Implements IRefreshable.Refresh
        If IsLoadedOnce Then LoadList()
    End Sub

    Private Sub LoadList()
        PanFavorites.Children.Clear()
        Dim Keys = ModFavorite.GetAll()
        If Keys.Count = 0 Then
            CardHint.Visibility = Visibility.Visible
            PanFavorites.Children.Add(New TextBlock With {
                .Text = "暂无收藏。到资源列表点击星标收藏喜欢的资源吧。",
                .FontSize = 12, .Foreground = New SolidColorBrush(New MyColor("#909090"))})
            Return
        End If
        CardHint.Visibility = Visibility.Collapsed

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

        Dim Loaded As New List(Of ResourceProject)
        For Each Pair In ByPlatform
            Try
                Loaded.AddRange(ResourceProject.FromProjectIds(Pair.Value, Pair.Key))
            Catch ex As Exception
                Logger.Warn(ex, $"[收藏夹] 加载 {Pair.Key} 资源失败")
            End Try
        Next

        If Loaded.Count = 0 Then
            PanFavorites.Children.Add(New TextBlock With {
                .Text = "收藏的资源加载失败，请检查网络后重试。",
                .FontSize = 12, .Foreground = New SolidColorBrush(New MyColor("#909090"))})
            Return
        End If

        For Each Project In Loaded
            Dim Card = Project.ToResourceItem(True, True)
            PanFavorites.Children.Add(Card)
        Next
    End Sub

End Class
