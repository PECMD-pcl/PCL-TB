Imports Newtonsoft.Json.Linq
Imports System.Net

''' <summary>
''' 【PCL TB】反馈页公共设施：检测 GitHub 仓库是否启用了 Issues。
''' fork 仓库默认禁用 Issues，未启用时 /issues/new 会 404。
''' </summary>
Public Module ModFeedback

    Private Const Repo As String = "PECMD-pcl/PCL-TB"
    Private Const RepoApi As String = "https://api.github.com/repos/" & Repo
    Private ReadOnly Mirrors As String() = {"https://ghfast.top/", "https://gh-proxy.com/", "https://ghproxy.net/"}
    Private CachedEnabled As Boolean? = Nothing

    Public Function IssuesEnabled() As Boolean
        If CachedEnabled.HasValue Then Return CachedEnabled.Value
        Dim Raw As String = Nothing
        For Each Prefix As String In (New String() {""}).Concat(Mirrors)
            Try
                Dim Req As HttpWebRequest = CType(WebRequest.Create(Prefix & RepoApi), HttpWebRequest)
                Req.UserAgent = "PCLTB-Feedback"
                Req.Timeout = 6000
                Req.ReadWriteTimeout = 6000
                Req.AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate
                Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
                    Using Reader As New IO.StreamReader(Resp.GetResponseStream(), Text.Encoding.UTF8)
                        Raw = Reader.ReadToEnd()
                    End Using
                End Using
                If Raw IsNot Nothing Then Exit For
            Catch ex As Exception
                Logger.Info($"[Feedback] 检测仓库状态 {If(Prefix = "", "直连", Prefix)} 失败：{ex.Message}")
            End Try
        Next
        If Raw Is Nothing Then
            '网络失败时乐观处理，让页面自己提示获取失败
            Return True
        End If
        Try
            Dim Obj = JObject.Parse(Raw)
            CachedEnabled = CBool(Obj("has_issues"))
            Logger.Info($"[Feedback] 仓库 Issues 状态：{CachedEnabled.Value}")
            Return CachedEnabled.Value
        Catch ex As Exception
            Logger.Warn(ex, "[Feedback] 解析仓库状态失败")
            Return True
        End Try
    End Function

    Public Sub ResetCache()
        CachedEnabled = Nothing
    End Sub

End Module
