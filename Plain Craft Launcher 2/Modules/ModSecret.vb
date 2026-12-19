'由于包含加解密等安全信息，本文件中的部分代码已被删除

Friend Module ModSecret

    '标注 PCL 的不同分支，仅用于替换标记
    Public Const VersionBranchMain As String = "OpenSource"
    '在开源版的注册表与常规版的注册表隔离，以防数据冲突
    Public Const RegFolder As String = "PCLDebug"
    '用于微软登录的 ClientId
    'PCL2 走的是 login.microsoftonline.com/consumers 的 v2.0 设备码流程，
    '该端点没有可用的“共享第一方 ID”——00000000402b5328 仅存在于旧的 live.com v1.0 目录，
    '在 v2.0 consumers 目录下会报 AADSTS700016（应用找不到）。因此必须用自己的 Azure 应用。
    '填入方式二选一：
    '  1) 设置环境变量 PCL_MS_CLIENT_ID（推荐，密钥不进源码）
    '  2) 直接把下面空串改成你的“应用程序(客户端) ID”
    '注册要点：账户类型选“仅个人 Microsoft 帐户”，不要加重定向 URI，
    '          在“身份验证→高级设置”里开启“允许公共客户端流”，并启用 Live SDK 支持。
    Public OAuthClientId As String = If(Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID"), "1074030e-f30a-4720-81fa-928dd45e414b")
    'CurseForge API Key
    Public CurseForgeAPIKey As String = If(Environment.GetEnvironmentVariable("PCL_CURSEFORGE_API_KEY"), "")
    '用于匿名数据收集的腾讯云日志服务上报 URL，形如 https://{region}.cls.tencentcs.com/track?topic_id={topic_id}
    Public Const ClsBaseUrl As String = ""

#Region "网络鉴权"

    ' 已恢复 MC 下载功能：原开源版为遵守相关法规默认设为 True（在下载页直接抛“合规”提示并隐藏入口）。
    ' 改为 False 后，全程序 15 处 If RestrictMcDownload 分支在编译时失效，MC 原版/Forge/Fabric 等下载恢复正常。
    Public Const RestrictMcDownload As Boolean = False
    Friend Function SecretCdnSign(UrlWithMark As String) As String
        If Not UrlWithMark.EndsWithF("{CDN}") Then Return UrlWithMark
        Return UrlWithMark.Replace("{CDN}", "").Replace(" ", "%20")
    End Function
    ''' <summary>
    ''' 设置 Headers 的 UA、Referer。
    ''' </summary>
    Friend Sub SecretHeadersSign(Url As String, ByRef Req As HttpRequestMessage, Optional SimulateBrowserHeaders As Boolean = False)
        If Not Req.Headers.UserAgent.Any Then
            If Url.Contains("baidupcs.com") OrElse Url.Contains("baidu.com") Then
                Req.Headers.Add("User-Agent", "LogStatistic")  '#4951
            ElseIf SimulateBrowserHeaders Then
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)} Mozilla/5.0 AppleWebKit/537.36 Chrome/63.0.3239.132 Safari/537.36")
            Else
                Req.Headers.Add("User-Agent", $"PCL2/{VersionBaseName}.{CInt(BuildType)}")
            End If
        End If
        If Not SimulateBrowserHeaders Then Req.Headers.Add("Referer", $"http://{VersionCode}.open.pcl2.server/")
        If Url.Contains("api.curseforge.com") OrElse Url.Contains("forgecdn.net") Then Req.Headers.Add("x-api-key", CurseForgeAPIKey)
    End Sub

#End Region

#Region "主题"

    Public Color1 As New MyColor(52, 61, 74)
    Public Color2 As New MyColor(11, 91, 203)
    Public Color3 As New MyColor(19, 112, 243)
    Public Color4 As New MyColor(72, 144, 245)
    Public Color5 As New MyColor(150, 192, 249)
    Public Color6 As New MyColor(213, 230, 253)
    Public Color7 As New MyColor(222, 236, 253)
    Public Color8 As New MyColor(234, 242, 254)
    Public ColorBg0 As New MyColor(150, 192, 249)
    Public ColorBg1 As New MyColor(190, Color7)
    Public ColorGray1 As New MyColor(64, 64, 64)
    Public ColorGray2 As New MyColor(115, 115, 115)
    Public ColorGray3 As New MyColor(140, 140, 140)
    Public ColorGray4 As New MyColor(166, 166, 166)
    Public ColorGray5 As New MyColor(204, 204, 204)
    Public ColorGray6 As New MyColor(235, 235, 235)
    Public ColorGray7 As New MyColor(240, 240, 240)
    Public ColorGray8 As New MyColor(245, 245, 245)
    Public ColorSemiTransparent As New MyColor(1, Color8)

    Public ThemeNow As Integer = -1
    Public ColorHue As Integer = 210, ColorSat As Integer = 85, ColorLightAdjust As Integer = 0, ColorHueTopbarDelta As OneOf(Of Integer, Integer()) = 0
    Public ThemeDontClick As Integer = 0

    Public Sub ThemeRefresh(Optional NewTheme As Integer = -1)
        Try
            If ThemeNow = NewTheme AndAlso NewTheme >= 0 Then Return
            If NewTheme >= 0 Then ThemeNow = NewTheme

            '根据选择的主题设置 HSL 基准值（预设主题）。
            '注：开源版 ModSecret 中该 Select Case 被删除，导致无论选哪个主题都停留在默认蓝色（ColorHue=210）。
            '以下色相/饱和度取自 PCL2 各预设主题的标准定义，恢复主题切换的实际换色效果。
            '自定义主题（14）沿用滑块设置，不在此覆盖。
            If NewTheme >= 0 Then
                Select Case NewTheme
                    Case 0 '龙猫蓝
                        ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 1 '甜柠青
                        ColorHue = 172 : ColorSat = 72 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 2 '小草绿
                        ColorHue = 128 : ColorSat = 78 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 3 '菠萝黄
                        ColorHue = 47 : ColorSat = 92 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 4 '橡木棕
                        ColorHue = 25 : ColorSat = 66 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 5 '玄素黑（暗色基调，压低亮度）
                        ColorHue = 210 : ColorSat = 60 : ColorLightAdjust = -16 : ColorHueTopbarDelta = 0
                    Case 6 '清梅彩
                        ColorHue = 300 : ColorSat = 55 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 7 '铁升粉
                        ColorHue = 338 : ColorSat = 75 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 8 '秋仪金
                        ColorHue = 42 : ColorSat = 88 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 9 '活跃橙
                        ColorHue = 18 : ColorSat = 90 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 10 '跳跃红
                        ColorHue = 0 : ColorSat = 82 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 11 '极客蓝
                        ColorHue = 222 : ColorSat = 92 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 12 '神秘紫
                        ColorHue = 268 : ColorSat = 72 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 13 '欧皇彩
                        ColorHue = 35 : ColorSat = 95 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                    Case 14 '自定义：保留滑块设置的 ColorHue/ColorSat/ColorLightAdjust，不覆盖
                    Case Else
                        ColorHue = 210 : ColorSat = 85 : ColorLightAdjust = 0 : ColorHueTopbarDelta = 0
                End Select
            End If

            Color1 = New MyColor().FromHSL2(ColorHue, ColorSat * 0.2, 25 + ColorLightAdjust * 0.3)
            Color2 = New MyColor().FromHSL2(ColorHue, ColorSat, 45 + ColorLightAdjust)
            Color3 = New MyColor().FromHSL2(ColorHue, ColorSat, 55 + ColorLightAdjust)
            Color4 = New MyColor().FromHSL2(ColorHue, ColorSat, 65 + ColorLightAdjust)
            Color5 = New MyColor().FromHSL2(ColorHue, ColorSat, 80 + ColorLightAdjust * 0.4)
            Color6 = New MyColor().FromHSL2(ColorHue, ColorSat, 91 + ColorLightAdjust * 0.1)
            Color7 = New MyColor().FromHSL2(ColorHue, ColorSat, 95)
            Color8 = New MyColor().FromHSL2(ColorHue, ColorSat, 97)
            ColorBg0 = Color4 * 0.4 + Color5 * 0.4 + ColorGray4 * 0.2
            ColorBg1 = New MyColor(190, Color7)

            ColorSemiTransparent = New MyColor(1, Color8)
            Application.Current.Resources("ColorBrush1") = New SolidColorBrush(Color1)
            Application.Current.Resources("ColorBrush2") = New SolidColorBrush(Color2)
            Application.Current.Resources("ColorBrush3") = New SolidColorBrush(Color3)
            Application.Current.Resources("ColorBrush4") = New SolidColorBrush(Color4)
            Application.Current.Resources("ColorBrush5") = New SolidColorBrush(Color5)
            Application.Current.Resources("ColorBrush6") = New SolidColorBrush(Color6)
            Application.Current.Resources("ColorBrush7") = New SolidColorBrush(Color7)
            Application.Current.Resources("ColorBrush8") = New SolidColorBrush(Color8)
            Application.Current.Resources("ColorBrushBg0") = New SolidColorBrush(ColorBg0)
            Application.Current.Resources("ColorBrushBg1") = New SolidColorBrush(ColorBg1)
            Application.Current.Resources("ColorObject1") = CType(Color1, Color)
            Application.Current.Resources("ColorObject2") = CType(Color2, Color)
            Application.Current.Resources("ColorObject3") = CType(Color3, Color)
            Application.Current.Resources("ColorObject4") = CType(Color4, Color)
            Application.Current.Resources("ColorObject5") = CType(Color5, Color)
            Application.Current.Resources("ColorObject6") = CType(Color6, Color)
            Application.Current.Resources("ColorObject7") = CType(Color7, Color)
            Application.Current.Resources("ColorObject8") = CType(Color8, Color)
            Application.Current.Resources("ColorObjectBg0") = CType(ColorBg0, Color)
            Application.Current.Resources("ColorObjectBg1") = CType(ColorBg1, Color)
            ThemeRefreshMain()
        Catch ex As Exception
            Logger.Error(ex, "刷新主题颜色失败", LogBehavior.Toast)
        End Try
    End Sub
    Public Sub ThemeRefreshMain()
        RunInUi(
        Sub()
            If Not FrmMain.IsLoaded Then Return
            '顶部条背景
            Dim Brush = New LinearGradientBrush With {.EndPoint = New Point(1, 0), .StartPoint = New Point(0, 0)}
            Dim Deltas = ColorHueTopbarDelta.Switch(Function(d) New Integer() {-d, 0, d}, Function(d) d)
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0, .Color = New MyColor().FromHSL2(ColorHue + Deltas(0), ColorSat, 48 + ColorLightAdjust)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 0.5, .Color = New MyColor().FromHSL2(ColorHue + Deltas(1), ColorSat, 54 + ColorLightAdjust)})
            Brush.GradientStops.Add(New GradientStop With {.Offset = 1, .Color = New MyColor().FromHSL2(ColorHue + Deltas(2), ColorSat, 48 + ColorLightAdjust)})
            FrmMain.PanTitle.Background = Brush
            FrmMain.PanTitle.Background.Freeze()
            '主页面背景
            If Settings.Get(Of Boolean)("UiBackgroundColorful") Then
                Brush = New LinearGradientBrush With {.EndPoint = New Point(0.1, 1), .StartPoint = New Point(0.9, 0)}
                Brush.GradientStops.Add(New GradientStop With {.Offset = -0.1, .Color = New MyColor().FromHSL2(ColorHue - 15, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 0.4, .Color = New MyColor().FromHSL2(ColorHue, ColorSat * 0.8, 91)})
                Brush.GradientStops.Add(New GradientStop With {.Offset = 1.1, .Color = New MyColor().FromHSL2(ColorHue + 15, ColorSat * 0.8, 91)})
                FrmMain.PanForm.Background = Brush
            Else
                FrmMain.PanForm.Background = New MyColor(245, 245, 245)
            End If
            FrmMain.PanForm.Background.Freeze()
        End Sub)
    End Sub
    Friend Sub ThemeCheckAll(EffectSetup As Boolean)
        '开源版：直接解锁全部隐藏主题，使其可选。
        '说明：原官方逻辑会按赞助等级 / 反馈 / 正版登录等条件逐个判断是否解锁，相关代码已在开源版被删除。
        '这里统一视为全部已解锁，启用隐藏主题单选框，并移除遮挡点击的“灰色占位 / 解锁遮罩”控件。
        If FrmSetupUI Is Nothing Then Return
        For Each Id In {5, 6, 7, 8, 9, 10, 11, 12, 13, 14}
            If ThemeCheckOne(Id) Then
                Dim Radio = TryCast(FrmSetupUI.FindName("RadioLauncherTheme" & Id), MyRadioBox)
                If Radio IsNot Nothing Then
                    Radio.IsEnabled = True
                    If Id = 5 Then Radio.Opacity = 1 '玄素黑：恢复真实控件可见度（原 Opacity=0，由灰色占位遮挡）
                End If
            End If
        Next
        '移除遮挡点击的“灰色占位 / 解锁遮罩”控件（玄素黑灰框、各解锁提示层）
        For Each Name In {"RadioLauncherTheme5Gray", "LabLauncherTheme5Unlock", "LabLauncherTheme8Copy", "LabLauncherTheme9Copy", "LabLauncherTheme11Click", "PanLauncherHide"}
            Dim Overlay = TryCast(FrmSetupUI.FindName(Name), FrameworkElement)
            If Overlay IsNot Nothing Then Overlay.Visibility = Visibility.Collapsed
        Next
    End Sub
    Friend Function ThemeCheckOne(Id As Integer) As Boolean
        Return True
    End Function
    Friend Function ThemeUnlock(Id As Integer, Optional ShowDoubleHint As Boolean = True, Optional UnlockHint As String = Nothing) As Boolean
        Return False
    End Function

#End Region

#Region "更新"

    Friend Sub UpdateCheckByButton()
        ModUpdate.CheckUpdateManually()
    End Sub

    Friend IsUpdateWaitingRestart As Boolean = False
    Public Sub UpdateRestart(TriggerRestartAndByEnd As Boolean)
    End Sub
    Public Sub UpdateReplace(ProcessId As Integer, OldFileName As String, NewFileName As String, TriggerRestart As Boolean)
    End Sub

    Friend Function DownloadLatestPCL(TargetBuildType As BuildTypes, LoaderToSyncProgress As LoaderBase) As String
        '注意：如果要自行实现这个功能，请换用另一个文件路径，以免与官方版本冲突
        Return $"{Paths.AppDataThenName}UpdateBase.{TargetBuildType}.exe"
    End Function

#End Region

#Region "联网配置"

    ''' <summary>
    ''' 联网获取的配置信息。
    ''' 若获取失败或仍在获取中，可能为 Nothing。
    ''' </summary>
    Public ServerConfig As JObject

    Public ServerLoader As New LoaderTask(Of Integer, Integer)("PCL 配置更新", Sub() Logger.Info("该版本中不包含更新通知功能……"), Priority:=ThreadPriority.BelowNormal) With
        {.ReloadTimeout = 1000 * 60 * 60} '超时 1 小时

#End Region

#Region "赞助等级"

    Public ReadOnly Property CurrentRank As DonationRank
        Get
            Return DonationRank.None
        End Get
    End Property

    Public Sub InputPotatoCode(IsUpdating As Boolean)
    End Sub
    Friend Sub GeneratePotatoCode()
    End Sub

    ''' <summary>
    ''' 获取设备识别码。
    ''' </summary>
    Friend Function GetIdentify() As String
        Return "0000-0000-0000-0000"
    End Function

#End Region

End Module
