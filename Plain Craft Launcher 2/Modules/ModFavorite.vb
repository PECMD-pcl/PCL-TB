Imports System.Collections.Generic
Imports Newtonsoft.Json.Linq

''' <summary>
''' 【PCL TB】社区资源收藏管理（支持收藏夹分类）。
''' 存储为 JSON 数组：[{"key":"平台:ID","folder":"分类名"}...]，folder 为空表示未分类。
''' 自动兼容旧格式（"平台:ID|平台:ID"）并在首次访问时迁移。
''' 分类列表单独存于 ResourceFavoritesFolders（| 分隔）。
''' </summary>
Module ModFavorite

    Private Const SettingKey As String = "ResourceFavorites"
    Private Const FolderKey As String = "ResourceFavoritesFolders"

    Public Class FavoriteItem
        Public Property Key As String = ""
        Public Property Folder As String = ""
    End Class

    ''' <summary>生成某个工程的唯一键。</summary>
    Public Function MakeKey(Project As ResourceProject) As String
        If Project Is Nothing Then Return ""
        Return Project.Platform.ToString & ":" & Project.Id
    End Function

    ''' <summary>读取全部收藏项（含分类信息），自动迁移旧格式。</summary>
    Public Function GetItems() As List(Of FavoriteItem)
        Dim Raw = Settings.Get(Of String)(SettingKey)
        Dim Result As New List(Of FavoriteItem)
        If String.IsNullOrEmpty(Raw) Then Return Result
        '新格式：JSON 数组
        If Raw.TrimStart.StartsWith("[") Then
            Try
                Dim Arr = JArray.Parse(Raw)
                For Each Tok In Arr
                    Dim Obj = TryCast(Tok, JObject)
                    If Obj Is Nothing Then Continue For
                    Dim K = If(Obj("key")?.ToString, "")
                    If K = "" Then Continue For
                    Result.Add(New FavoriteItem With {.Key = K, .Folder = If(Obj("folder")?.ToString, "")})
                Next
                Return Result
            Catch ex As Exception
                Logger.Warn(ex, "[收藏夹] 解析 JSON 失败，尝试旧格式")
            End Try
        End If
        '旧格式：平台:ID|平台:ID → 迁移为未分类
        For Each K In Raw.Split("|"c)
            If String.IsNullOrEmpty(K) Then Continue For
            Result.Add(New FavoriteItem With {.Key = K, .Folder = ""})
        Next
        SaveItems(Result)
        Return Result
    End Function

    Private Sub SaveItems(Items As List(Of FavoriteItem))
        Dim Arr As New JArray()
        For Each Item In Items
            Arr.Add(New JObject From {
                {"key", Item.Key},
                {"folder", Item.Folder}
            })
        Next
        Settings.Set(SettingKey, Arr.ToString(Newtonsoft.Json.Formatting.None))
    End Sub

    ''' <summary>读取全部收藏键（兼容旧调用）。</summary>
    Public Function GetAll() As List(Of String)
        Return GetItems().Select(Function(i) i.Key).ToList()
    End Function

    ''' <summary>是否已收藏该工程。</summary>
    Public Function Contains(Project As ResourceProject) As Boolean
        Dim Key = MakeKey(Project)
        If Key = "" Then Return False
        Return GetItems().Any(Function(i) String.Equals(i.Key, Key, StringComparison.OrdinalIgnoreCase))
    End Function

    ''' <summary>切换收藏状态，返回切换后是否已收藏。</summary>
    Public Function Toggle(Project As ResourceProject) As Boolean
        Dim Key = MakeKey(Project)
        If Key = "" Then Return False
        Dim Items = GetItems()
        Dim Existing = Items.FirstOrDefault(Function(i) String.Equals(i.Key, Key, StringComparison.OrdinalIgnoreCase))
        If Existing IsNot Nothing Then
            Items.Remove(Existing)
        Else
            Items.Add(New FavoriteItem With {.Key = Key, .Folder = ""})
        End If
        SaveItems(Items)
        Return Existing Is Nothing
    End Function

#Region "收藏夹分类"

    ''' <summary>获取所有自定义收藏夹名称。</summary>
    Public Function GetFolders() As List(Of String)
        Dim Raw = Settings.Get(Of String)(FolderKey)
        If String.IsNullOrEmpty(Raw) Then Return New List(Of String)
        Return Raw.Split("|"c).Where(Function(s) Not String.IsNullOrEmpty(s)).ToList()
    End Function

    Private Sub SaveFolders(Folders As List(Of String))
        Settings.Set(FolderKey, String.Join("|", Folders))
    End Sub

    ''' <summary>新建收藏夹，返回是否成功（重名或保留名失败）。</summary>
    Public Function AddFolder(Name As String) As Boolean
        If String.IsNullOrWhiteSpace(Name) Then Return False
        Name = Name.Trim
        If Name = "全部收藏" OrElse Name = "未分类" Then Return False
        Dim Folders = GetFolders()
        If Folders.Any(Function(f) String.Equals(f, Name, StringComparison.OrdinalIgnoreCase)) Then Return False
        Folders.Add(Name)
        SaveFolders(Folders)
        Return True
    End Function

    ''' <summary>删除收藏夹，其中的收藏移入未分类。</summary>
    Public Function RemoveFolder(Name As String) As Boolean
        Dim Folders = GetFolders()
        If Not Folders.Remove(Name) Then Return False
        SaveFolders(Folders)
        Dim Items = GetItems()
        For Each Item In Items
            If String.Equals(Item.Folder, Name, StringComparison.OrdinalIgnoreCase) Then Item.Folder = ""
        Next
        SaveItems(Items)
        Return True
    End Function

    ''' <summary>重命名收藏夹。</summary>
    Public Function RenameFolder(OldName As String, NewName As String) As Boolean
        If String.IsNullOrWhiteSpace(NewName) Then Return False
        If NewName = "全部收藏" OrElse NewName = "未分类" Then Return False
        Dim Folders = GetFolders()
        Dim Idx = Folders.FindIndex(Function(f) String.Equals(f, OldName, StringComparison.OrdinalIgnoreCase))
        If Idx < 0 Then Return False
        If Folders.Any(Function(f) String.Equals(f, NewName, StringComparison.OrdinalIgnoreCase)) Then Return False
        Folders(Idx) = NewName
        SaveFolders(Folders)
        Dim Items = GetItems()
        For Each Item In Items
            If String.Equals(Item.Folder, OldName, StringComparison.OrdinalIgnoreCase) Then Item.Folder = NewName
        Next
        SaveItems(Items)
        Return True
    End Function

    ''' <summary>把若干收藏键移动到指定分类（空字符串=未分类）。</summary>
    Public Sub MoveToFolder(Keys As IEnumerable(Of String), Folder As String)
        Dim KeySet = New HashSet(Of String)(Keys, StringComparer.OrdinalIgnoreCase)
        Dim Items = GetItems()
        For Each Item In Items
            If KeySet.Contains(Item.Key) Then Item.Folder = Folder
        Next
        SaveItems(Items)
    End Sub

    ''' <summary>按分类获取收藏键；Folder 为 Nothing 表示全部。</summary>
    Public Function GetByFolder(Folder As String) As List(Of String)
        Dim Items = GetItems()
        If Folder Is Nothing Then Return Items.Select(Function(i) i.Key).ToList()
        If Folder = "未分类" Then Return Items.Where(Function(i) String.IsNullOrEmpty(i.Folder)).Select(Function(i) i.Key).ToList()
        Return Items.Where(Function(i) String.Equals(i.Folder, Folder, StringComparison.OrdinalIgnoreCase)).Select(Function(i) i.Key).ToList()
    End Function

    ''' <summary>获取某个收藏所属分类。</summary>
    Public Function GetFolderOf(Key As String) As String
        Dim Item = GetItems().FirstOrDefault(Function(i) String.Equals(i.Key, Key, StringComparison.OrdinalIgnoreCase))
        Return If(Item?.Folder, "")
    End Function

#End Region

End Module
