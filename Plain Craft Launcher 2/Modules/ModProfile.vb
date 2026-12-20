Imports Newtonsoft.Json.Linq

'【PCL TB】用户档案系统（参照 PCL CE）
'在 TB 现有账户缓存之上提供统一的多档案管理：列出/新增/切换/删除。
'切换档案时把该档案的登录数据写回 TB 现有缓存，启动游戏仍走 TB 原逻辑，无需改 ModLaunch。
Module ModProfile

    Public Const SettingKey As String = "ProfileList"       '档案列表 JSON
    Public Const CurrentKey As String = "ProfileCurrent"    '当前档案 UUID

    ''' <summary>档案验证类型</summary>
    Public Enum ProfileType
        Microsoft = 5
        ThirdParty = 3
        Offline = 0
    End Enum

    ''' <summary>单个档案</summary>
    Public Class ProfileEntry
        Public Property Uuid As String = ""
        Public Property Name As String = ""
        Public Property Type As ProfileType = ProfileType.Offline
        Public Property ServerName As String = ""      '第三方验证服务器显示名
        Public Property ServerUrl As String = ""
        'MS
        Public Property OAuthRefresh As String = ""
        Public Property Access As String = ""
        Public Property ProfileJson As String = ""
        Public Property Expires As Long = 0
        '第三方
        Public Property AuthUser As String = ""
        Public Property AuthPass As String = ""
        Public Property AuthUuid As String = ""
        Public Property AuthAccess As String = ""
        Public Property AuthClient As String = ""
        '离线皮肤
        Public Property SkinType As Integer = 0
        Public Property SkinId As String = ""
    End Class

    Private _List As New List(Of ProfileEntry)
    Public ReadOnly Property ProfileItems As List(Of ProfileEntry)
        Get
            Return _List
        End Get
    End Property

    ''' <summary>从 Settings 加载档案；首次自动迁移 TB 现有账户缓存</summary>
    Public Sub ProfileLoad()
        _List.Clear()
        Dim Raw = Settings.Get(Of String)(SettingKey)
        If Not String.IsNullOrWhiteSpace(Raw) AndAlso Raw <> "[]" Then
            Try
                Dim Arr = JArray.Parse(Raw)
                For Each Tok In Arr
                    _List.Add(Tok.ToObject(Of ProfileEntry)())
                Next
            Catch ex As Exception
                Logger.Error(ex, "[Profile] 档案列表解析失败，已重置")
                _List.Clear()
            End Try
        Else
            MigrateFromLegacy()
        End If
    End Sub

    ''' <summary>把 TB 现有账户缓存迁移成档案（仅首次）</summary>
    Private Sub MigrateFromLegacy()
        Try
            '微软账号：LoginMsJson 里每个账号一个档案
            Dim MsJson = Settings.Get(Of String)("LoginMsJson")
            If Not String.IsNullOrWhiteSpace(MsJson) AndAlso MsJson <> "{}" Then
                Dim Obj = JObject.Parse(MsJson)
                For Each Prop In Obj.Properties()
                    _List.Add(New ProfileEntry With {
                        .Uuid = Guid.NewGuid().ToString("N"),
                        .Name = Prop.Name,
                        .Type = ProfileType.Microsoft,
                        .OAuthRefresh = Prop.Value.ToString()
                    })
                Next
            End If
            '第三方账号
            If Settings.Get(Of String)("CacheAuthName") <> "" Then
                _List.Add(New ProfileEntry With {
                    .Uuid = Guid.NewGuid().ToString("N"),
                    .Name = Settings.Get(Of String)("CacheAuthName"),
                    .Type = ProfileType.ThirdParty,
                    .ServerName = Settings.Get(Of String)("CacheAuthServerName"),
                    .ServerUrl = Settings.Get(Of String)("CacheAuthServerServer"),
                    .AuthUser = Settings.Get(Of String)("CacheAuthUsername"),
                    .AuthPass = Settings.Get(Of String)("CacheAuthPass"),
                    .AuthUuid = Settings.Get(Of String)("CacheAuthUuid"),
                    .AuthAccess = Settings.Get(Of String)("CacheAuthAccess"),
                    .AuthClient = Settings.Get(Of String)("CacheAuthClient")
                })
            End If
            '离线账号（用 ¨ 分隔多个）
            Dim LegacyNames = Settings.Get(Of String)("LoginLegacyName")
            If Not String.IsNullOrWhiteSpace(LegacyNames) Then
                For Each Nm In LegacyNames.Split("¨"c)
                    If Nm.Trim = "" Then Continue For
                    _List.Add(New ProfileEntry With {
                        .Uuid = Guid.NewGuid().ToString("N"),
                        .Name = Nm.Trim,
                        .Type = ProfileType.Offline
                    })
                Next
            End If
        Catch ex As Exception
            Logger.Error(ex, "[Profile] 迁移旧账户失败")
        End Try
        If _List.Any() Then ProfileSave()
    End Sub

    ''' <summary>保存档案列表</summary>
    Public Sub ProfileSave()
        Dim Arr As New JArray
        For Each P In _List
            Arr.Add(JObject.FromObject(P))
        Next
        Settings.Set(SettingKey, Arr.ToString(Newtonsoft.Json.Formatting.None))
    End Sub

    ''' <summary>新增或更新档案（按 Uuid）</summary>
    Public Sub ProfileUpsert(P As ProfileEntry)
        If P.Uuid = "" Then P.Uuid = Guid.NewGuid().ToString("N")
        Dim Idx = _List.FindIndex(Function(x) x.Uuid = P.Uuid)
        If Idx >= 0 Then _List(Idx) = P Else _List.Add(P)
        ProfileSave()
    End Sub

    ''' <summary>删除档案</summary>
    Public Sub ProfileRemove(P As ProfileEntry)
        _List.RemoveAll(Function(x) x.Uuid = P.Uuid)
        If Settings.Get(Of String)(CurrentKey) = P.Uuid Then Settings.Set(CurrentKey, "")
        ProfileSave()
    End Sub

    ''' <summary>当前档案</summary>
    Public Function ProfileCurrent() As ProfileEntry
        Dim Cur = Settings.Get(Of String)(CurrentKey)
        Return _List.FirstOrDefault(Function(x) x.Uuid = Cur)
    End Function

    ''' <summary>档案显示信息</summary>
    Public Function ProfileInfo(P As ProfileEntry) As String
        Select Case P.Type
            Case ProfileType.Microsoft
                Return "正版验证"
            Case ProfileType.ThirdParty
                Return If(P.ServerName = "", "第三方验证", "第三方验证 / " & P.ServerName)
            Case Else
                Return "离线验证"
        End Select
    End Function

    ''' <summary>选择档案：把数据写回 TB 缓存</summary>
    Public Sub ProfileSelect(P As ProfileEntry)
        Settings.Set(CurrentKey, P.Uuid)
        Select Case P.Type
            Case ProfileType.Microsoft
                Settings.Set("LoginType", McLoginType.Ms)
                Settings.Set("CacheMsV2OAuthRefresh", P.OAuthRefresh)
                Settings.Set("CacheMsV2Name", P.Name)
                Settings.Set("CacheMsV2Uuid", P.Uuid)
                Settings.Set("CacheMsV2Access", P.Access)
                Settings.Set("CacheMsV2ProfileJson", If(P.ProfileJson, "{}"))
                Settings.Set("CacheMsV2Expires", P.Expires)
                '同步到 LoginMsJson 下拉框
                Dim MsJson = If(Settings.Get(Of String)("LoginMsJson"), "{}").DeserializeJson()
                If TypeOf MsJson Is JObject Then MsJson(P.Name) = P.OAuthRefresh
                Settings.Set("LoginMsJson", MsJson.ToString(Newtonsoft.Json.Formatting.None))
            Case ProfileType.ThirdParty
                Settings.Set("LoginType", McLoginType.Auth)
                Settings.Set("CacheAuthServerName", P.ServerName)
                Settings.Set("CacheAuthServerServer", P.ServerUrl)
                Settings.Set("CacheAuthName", P.Name)
                Settings.Set("CacheAuthUuid", P.AuthUuid)
                Settings.Set("CacheAuthAccess", P.AuthAccess)
                Settings.Set("CacheAuthClient", P.AuthClient)
                Settings.Set("CacheAuthUsername", P.AuthUser)
                Settings.Set("CacheAuthPass", P.AuthPass)
            Case ProfileType.Offline
                Settings.Set("LoginType", McLoginType.Legacy)
                Settings.Set("LaunchSkinType", P.SkinType)
                Settings.Set("LaunchSkinID", P.SkinId)
                '离线名放进下拉框（已存在则不重复）
                Dim Names As New List(Of String)
                If Settings.Get(Of String)("LoginLegacyName") <> "" Then Names.AddRange(Settings.Get(Of String)("LoginLegacyName").Split("¨"c))
                If Not Names.Contains(P.Name) Then Names.Insert(0, P.Name)
                Settings.Set("LoginLegacyName", Names.Join("¨"c))
        End Select
        Logger.Info("[Profile] 已切换档案：" & P.Name & "（" & ProfileInfo(P) & "）")
    End Sub

    ''' <summary>捕获当前 TB 缓存里的登录状态，更新/创建档案。返回更新后的档案。</summary>
    Public Function ProfileCapture(Optional Existing As ProfileEntry = Nothing) As ProfileEntry
        Dim P As ProfileEntry = Existing
        If P Is Nothing Then
            P = New ProfileEntry With {.Uuid = Guid.NewGuid().ToString("N")}
        End If
        Select Case Settings.Get(Of McLoginType)("LoginType")
            Case McLoginType.Ms
                P.Type = ProfileType.Microsoft
                P.Name = Settings.Get(Of String)("CacheMsV2Name")
                P.OAuthRefresh = Settings.Get(Of String)("CacheMsV2OAuthRefresh")
                P.Access = Settings.Get(Of String)("CacheMsV2Access")
                P.ProfileJson = Settings.Get(Of String)("CacheMsV2ProfileJson")
                P.Expires = Settings.Get(Of Long)("CacheMsV2Expires")
            Case McLoginType.Auth
                P.Type = ProfileType.ThirdParty
                P.Name = Settings.Get(Of String)("CacheAuthName")
                P.ServerName = Settings.Get(Of String)("CacheAuthServerName")
                P.ServerUrl = Settings.Get(Of String)("CacheAuthServerServer")
                P.AuthUser = Settings.Get(Of String)("CacheAuthUsername")
                P.AuthPass = Settings.Get(Of String)("CacheAuthPass")
                P.AuthUuid = Settings.Get(Of String)("CacheAuthUuid")
                P.AuthAccess = Settings.Get(Of String)("CacheAuthAccess")
                P.AuthClient = Settings.Get(Of String)("CacheAuthClient")
            Case McLoginType.Legacy
                P.Type = ProfileType.Offline
                P.Name = Settings.Get(Of String)("LoginLegacyName").ToString.BeforeFirst("¨")
                P.SkinType = Settings.Get(Of Integer)("LaunchSkinType")
                P.SkinId = Settings.Get(Of String)("LaunchSkinID")
        End Select
        ProfileUpsert(P)
        Return P
    End Function

End Module
