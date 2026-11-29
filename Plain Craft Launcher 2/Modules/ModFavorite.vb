Imports System.Collections.Generic

''' <summary>
''' 【PCL TB】社区资源收藏管理。
''' 收藏以「平台:工程ID」的字符串存入 Settings（用 | 分隔），跨重启保留。
''' </summary>
Module ModFavorite

    Private Const SettingKey As String = "ResourceFavorites"

    ''' <summary>生成某个工程的唯一键。</summary>
    Public Function MakeKey(Project As ResourceProject) As String
        If Project Is Nothing Then Return ""
        Return Project.Platform.ToString & ":" & Project.Id
    End Function

    ''' <summary>读取全部收藏键。</summary>
    Public Function GetAll() As List(Of String)
        Dim Raw = Settings.Get(Of String)(SettingKey)
        If String.IsNullOrEmpty(Raw) Then Return New List(Of String)
        Return Raw.Split("|"c).Where(Function(s) Not String.IsNullOrEmpty(s)).ToList()
    End Function

    ''' <summary>是否已收藏该工程。</summary>
    Public Function Contains(Project As ResourceProject) As Boolean
        Dim Key = MakeKey(Project)
        If Key = "" Then Return False
        Return GetAll().Contains(Key)
    End Function

    ''' <summary>切换收藏状态，返回切换后是否已收藏。</summary>
    Public Function Toggle(Project As ResourceProject) As Boolean
        Dim Key = MakeKey(Project)
        If Key = "" Then Return False
        Dim List = GetAll()
        If List.Contains(Key) Then
            List.Remove(Key)
        Else
            List.Add(Key)
        End If
        Settings.Set(SettingKey, String.Join("|", List))
        Return List.Contains(Key)
    End Function

End Module
