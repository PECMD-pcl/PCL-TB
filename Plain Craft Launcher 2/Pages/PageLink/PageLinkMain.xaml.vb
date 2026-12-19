Imports System.Collections.ObjectModel
Imports System.Globalization
Imports System.Net.Sockets
Imports System.Reflection
Imports PCL

Public Class PageLinkMain
    Private Const INVITE_CODE_VERSION As Integer = 2

    '===============================
    '  状态机与前端页面
    '===============================

#Region "状态管理"

    Public Enum LinkStates
        Waiting
        Loading
        Failed
        Finished
    End Enum
    Public Shared LinkState As LinkStates = LinkStates.Waiting

    ''' <summary>
    ''' 切换到指定的状态。
    ''' </summary>
    Private Sub ChangeState(NewState As LinkStates)
        If LinkState = NewState Then Return
        Dim OldState = LinkState
        LinkState = NewState
        Logger.Info($"主状态由 {OldState} 变更为 {NewState}")
        '触发状态切换
        RunInUi(
        Sub()
            Select Case NewState
                Case LinkStates.Waiting
                    SwitchToWaiting(OldState)
                Case LinkStates.Loading
                    SwitchToLoading(OldState)
                Case LinkStates.Failed
                    SwitchToFailed(OldState)
                Case LinkStates.Finished
                    SwitchToFinished(OldState)
            End Select
        End Sub)
    End Sub

    '让加载器的 成功/失败 事件触发状态切换
    Private Sub LoaderInit() Handles Me.Initialized
        PageLoaderInit(Load, PanLoad, PanContent, PanAlways, LinkLoader, AutoRun:=False)
        AddHandler LinkLoader.OnStateChangedUi,
        Sub(Loader As LoaderBase, NewState As LoadState, OldState As LoadState)
            Select Case NewState
                Case LoadState.Finished
                    ChangeState(LinkStates.Finished)
                Case LoadState.Failed
                    Telemetry("联机失败", "Exception", FilterUserName(Loader.Error.GetDisplay(True), "*"))
                    ChangeState(LinkStates.Failed)
            End Select
        End Sub
    End Sub

    '页面动画兼容
    Private Sub UpdatePanelVisibility() Handles Me.PageEnter
        '【PCL TB】联机页面模式：0=原版房间，1=好友列表（保留原版页面，在联机设置中切换）
        Dim FriendsMode As Boolean = Settings.Get(Of Integer)("LinkPageMode") = 1
        If FriendsMode Then
            If FrameFriends.Content Is Nothing Then FrameFriends.Navigate(New PageLinkFriends())
            FrameFriends.Visibility = Visibility.Visible
            FrmLinkMain.PanLoad.Visibility = Visibility.Collapsed
            FrmLinkMain.PanSelect.Visibility = Visibility.Collapsed
            FrmLinkMain.PanFinish.Visibility = Visibility.Collapsed
            FrmLinkMain.PanAlways.Visibility = Visibility.Collapsed
        Else
            FrameFriends.Visibility = Visibility.Collapsed
            FrmLinkMain.PanLoad.Visibility = Visibility.Visible
            FrmLinkMain.PanSelect.Visibility = If(LinkState = LinkStates.Waiting, Visibility.Visible, Visibility.Collapsed)
            FrmLinkMain.PanFinish.Visibility = If(LinkState = LinkStates.Finished, Visibility.Visible, Visibility.Collapsed)
            FrmLinkMain.PanAlways.Visibility = Visibility.Visible
        End If
    End Sub

#End Region

#Region "初始页面 (Waiting)"

    '由任意状态切换到 Waiting
    Private Sub SwitchToWaiting(OldState As LinkStates)
        '加载器与进程状态
        LinkLoader.Cancel()
        SyncLock LinkLoader.LockState
            LinkLoader.State = LoadState.Waiting
        End SyncLock
        ProcessStop()
        '页面切换
        If OldState <> LinkStates.Finished Then
            '从完成页面退出时，PageOnContentExit 结束会触发 PageEnter 事件，这会调用 UpdatePanelVisibility
            '如果在现在提前调用了，会丢失完成页面的退出动画
            UpdatePanelVisibility()
        End If
        PageOnContentExit()
    End Sub

    '===============================
    '  页面 UI
    '===============================

    '创建
    Private Sub Create_MouseLeftButtonUp() Handles PanSelectCreate.MouseLeftButtonUp
        '输入端口号
        Dim Port As String = MyMsgBoxInput("输入端口", $"在单人游戏的暂停菜单选择 {vbLQ}对局域网开放{vbRQ}，然后输入端口数字。{vbCrLf}甚至可以输入其他游戏的端口……嗯……",
            ValidateRules:=New Collection(Of Validate) From {New ValidateInteger(1024, 65535)},
            HintText:="端口号")
        If Port Is Nothing Then Return
        '基础信息
        IsServerSide = True
        ServerPort = Port
        '生成 Terracotta / Scaffolding 协议邀请码：U/NNNN-NNNN-SSSS-SSSS
        '字符集 0-9 A-H J-N P-Z（共 34 个，去除易混淆的 I 与 O）
        '整体按小端 base-34 读成整数必须能被 7 整除（校验位）
        Dim ETChars = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ"
        Dim ETRng As New Random
        Dim ETDigit(15) As Integer 'ETDigit(0) 为最低位，即邀请码最左侧字符
        For i = 1 To 15
            ETDigit(i) = ETRng.Next(0, 34)
        Next
        '校验位：令整体 mod 7 == 0（因 34 ≡ -1 mod 7，故 V ≡ Σ Digit(p)·(-1)^p）
        Dim ETSum As Integer = 0
        For i = 1 To 15
            If i Mod 2 = 0 Then ETSum += ETDigit(i) Else ETSum -= ETDigit(i)
        Next
        ETSum = ((ETSum Mod 7) + 7) Mod 7
        ETDigit(0) = (7 - ETSum) Mod 7
        '拼出邀请码、网络名与网络密钥
        Dim ETCode As String = "U/", ETNet As String = "scaffolding-mc-", ETSecret As String = ""
        For i = 0 To 15
            If i = 4 OrElse i = 8 OrElse i = 12 Then ETCode &= "-"
            Dim c = ETChars(ETDigit(i))
            ETCode &= c
            If i < 8 Then
                If i = 4 Then ETNet &= "-"
                ETNet &= c
            Else
                If i = 12 Then ETSecret &= "-"
                ETSecret &= c
            End If
        Next
        CurrentInviteCode = ETCode
        NetworkName = ETNet
        NetworkSecret = ETSecret
        DiscoverNodeID = -1
        Logger.Info($"尝试创建房间，邀请码 {ETCode}，网络名 {NetworkName}，网络密码 {NetworkSecret}，端口 {ServerPort}")
        '启动
        ChangeState(LinkStates.Loading)
    End Sub

    '加入
    Private Shared LastCode As String = Nothing
    ''' <summary>
    ''' 输入邀请码，切换到联机页并立即加入房间。
    ''' </summary>
    Public Shared Sub Join() Handles PanSelectJoin.MouseLeftButtonUp
        Dim Code As String = MyMsgBoxInput("输入邀请码", "输入房主发给你的邀请码。",
            HintText:=If(String.IsNullOrEmpty(LastCode), "", "使用上一次的邀请码"))
        If Not String.IsNullOrEmpty(LastCode) AndAlso Code IsNot Nothing AndAlso Code = "" Then Code = LastCode
        If Code Is Nothing Then Return
        Join(Code)
    End Sub
    Public Sub JoinInternal(Code As String)
        If Code Is Nothing Then Return
        '基础格式校验
        Dim ValidateResult = ValidateCodeFormat(Code)
        If ValidateResult IsNot Nothing Then
            Hint(ValidateResult, HintType.Red)
            Return
        End If
        Code = FixCodeFormat(Code)
        Logger.Info($"实际使用的邀请码：{Code}")
        '基础信息（Terracotta / Scaffolding 协议：U/NNNN-NNNN-SSSS-SSSS）
        '端口不由邀请码携带，连接房主后由其 hostname（scaffolding-mc-server-{port}）自动发现
        IsServerSide = False
        ServerPort = 0
        Dim ETBody = Code.Substring(2).Replace("-", "")
        NetworkName = "scaffolding-mc-" & ETBody.Substring(0, 4) & "-" & ETBody.Substring(4, 4)
        NetworkSecret = ETBody.Substring(8, 4) & "-" & ETBody.Substring(12, 4)
        DiscoverNodeID = -1
        Logger.Info($"尝试加入房间，网络名 {NetworkName}，网络密码 {NetworkSecret}，端口 {ServerPort}，发现节点 {DiscoverNodeID}")
        '启动
        LastCode = Code
        ChangeState(LinkStates.Loading)
    End Sub
    Public Shared Function ValidateCodeFormat(Code As String) As String
        If Code Is Nothing Then Return "邀请码为空！"
        Code = FixCodeFormat(Code)
        'Terracotta / Scaffolding 协议：U/NNNN-NNNN-SSSS-SSSS
        If Code.StartsWithF("U/") Then
            Dim Body = Code.Substring(2).Replace("-", "")
            If Body.Length <> 16 Then Return "邀请码格式有误，请检查是否完整！"
            Dim ETChars = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ"
            Dim ETSum As Integer = 0
            For p = 0 To 15
                Dim idx = ETChars.IndexOf(Body(p))
                If idx < 0 Then Return "邀请码含有非法字符（仅限 0-9、A-H、J-N、P-Z）！"
                If p Mod 2 = 0 Then ETSum += idx Else ETSum -= idx
            Next
            ETSum = ((ETSum Mod 7) + 7) Mod 7
            If ETSum <> 0 Then Return "邀请码校验失败，请确认邀请码无误！"
            Return Nothing
        End If
        '旧版 PCL 邀请码（P....-....-....-..xxx）仍兼容
        If Not (Code.Length >= 14 AndAlso Code(0) = "P"c AndAlso Code(5) = "-"c AndAlso Code(11) = "-"c) Then
            Return "邀请码有误，请确认邀请码无误！"
        End If
        '校验版本
        If Code.Length >= 23 AndAlso Code(17) = "-"c AndAlso
            Val(Code.Substring(18, 2)) > INVITE_CODE_VERSION Then Return "你的 PCL 版本太老了，请在更新 PCL 之后再联机！"
        Return Nothing
    End Function
    Private Shared Function FixCodeFormat(Code As String) As String
        Code = Code.Between("【", "】").Between("[", "]") '从完整消息中提取
        Code = Code.Upper.Replace("O", "0").Replace("I", "1") '输入修正
        'Terracotta / Scaffolding 邀请码（U/...）不做旧版 PCL 兼容处理
        If Code.StartsWithF("U/") Then Return Code
        '版本 1 兼容
        If Code.Length >= 17 AndAlso (Code.Length < 23 OrElse (Code.Length >= 18 AndAlso Code(17) <> "-"c)) Then
            Code = Code.Substring(0, 17) & "-0105E"
        End If
        Return Code
    End Function

    '自动加入

    ''' <summary>
    ''' 切换到联机页并立即加入指定房间。
    ''' </summary>
    Public Shared Sub Join(Code As String)
        If LinkState <> LinkStates.Waiting Then
            Hint("你已经在联机房间中了！", HintType.Red)
        ElseIf FrmMain.PageCurrent = FormMain.PageType.Link Then
            FrmLinkMain.JoinInternal(Code)
        Else
            AutoJoinCode = Code
            FrmMain.PageChange(FormMain.PageType.Link, FormMain.PageSubType.LinkMain)
        End If
    End Sub
    '在进入页面时自动尝试加入房间
    Private Shared AutoJoinCode As String = Nothing
    Private Sub PanSelectJoin_Loaded() Handles PanSelectJoin.Loaded
        If AutoJoinCode Is Nothing Then Return
        If LinkState = LinkStates.Waiting Then JoinInternal(AutoJoinCode)
        AutoJoinCode = Nothing
    End Sub

#End Region

#Region "加载页面 (Loading | Failed)"

    '由 Waiting 或 Failed 状态切换到 Loading
    Private Sub SwitchToLoading(OldState As LinkStates)
        '清理变量
        Peers = Nothing
        FailCount = 0
        '加载器与进程状态
        LinkLoader.Start(IsForceRestart:=True)
        '页面切换会由 Loader 调用 MyPageRight 来触发
        'UI 更新
        UpdateProgressBar(0)
        LabLoadTitle.Text = If(IsServerSide, "创建房间中", "加入房间中")
        UpdateLoadingPage("正在初始化……", "准备初始化")
    End Sub

    '由 Loading 状态切换到 Failed
    Private Sub SwitchToFailed(OldState As LinkStates)
        '加载器与进程状态
        LinkLoader.Cancel()
        ProcessStop()
        'UI 更新
        UpdateProgressBar(1)
        '显示错误信息
        LabLoadTitle.Text = FailReason
        Dim Brief As String = LinkLoader.Error.GetDisplay(False)
        Dim InnerEx As Exception = LinkLoader.Error
        If InnerEx.Message.StartsWithF("$") Then Brief = InnerEx.Message
        Do Until InnerEx.InnerException Is Nothing
            InnerEx = InnerEx.InnerException
            If InnerEx.Message.StartsWithF("$") Then Brief = InnerEx.Message
        Loop
        LabLoadDesc.Text = If(Brief.StartsWithF("$"), Brief.TrimStart("$"), LinkLoader.Error.GetDisplay(True))
        Logger.Warn(LinkLoader.Error, LabLoadTitle.Text)
    End Sub

    '===============================
    '  页面 UI
    '===============================

    Private Sub UpdateLoadingPage(Title As String, FailBrief As String)
        If FailReason = FailBrief & "失败" Then Return
        FailReason = FailBrief & "失败"
        Logger.Info($"开始步骤：{Title}")
        RunInUiWait(
        Sub()
            If FrmLinkMain Is Nothing OrElse Not FrmLinkMain.LabLoadDesc.IsLoaded Then Return
            FrmLinkMain.LabLoadDesc.Text = Title
        End Sub)
    End Sub
    Private FailReason As String = "准备初始化"

    '取消加载
    Private Sub BtnLoadCancel_Click() Handles BtnLoadCancel.Click
        ChangeState(LinkStates.Waiting)
    End Sub

    '点击重试
    Private Sub CardLoad_MouseLeftButtonUp() Handles CardLoad.MouseLeftButtonUp
        ChangeState(LinkStates.Loading)
    End Sub

    '进度条
    Private Sub UpdateProgressBar(Optional Value As Double = -1)
        If Value = -1 Then Value = LinkLoader.Progress
        Dim DisplayingProgress As Double = ColumnProgressA.Width.Value
        If Math.Round(Value - DisplayingProgress, 3) = 0 Then Return
        If DisplayingProgress <= Value Then
            Dim NewProgress As Double = If(Value = 1, 1, DisplayingProgress +
                (Value - DisplayingProgress) ^ 2 * 0.5)
            AniStart({
                AaGridLengthWidth(ColumnProgressA, NewProgress - ColumnProgressA.Width.Value, 200),
                AaGridLengthWidth(ColumnProgressB, (1 - NewProgress) - ColumnProgressB.Width.Value, 200)
            }, "Link Progress")
        Else
            ColumnProgressA.Width = New GridLength(Value, GridUnitType.Star)
            ColumnProgressB.Width = New GridLength(1 - Value, GridUnitType.Star)
            AniStop("Link Progress")
        End If
    End Sub
    Private Sub CardLoad_SizeChanged() Handles CardLoad.SizeChanged
        RectProgressClip.Rect = New Rect(0, 0, CardLoad.ActualWidth, 12)
    End Sub

#End Region

#Region "完成页面 (Finished)"

    '由 Loading 状态切换到 Finished
    Private Sub SwitchToFinished(OldState As LinkStates)
        '由于只可能从加载器的完成事件触发，不需要管加载器
        UpdatePanelVisibility() '页面的实际切换会由 Loader 调用 MyPageRight 来触发

        'UI 更新
        If IsServerSide Then
            LabFinishTitle.Text = "已创建房间"
            LabFinishDesc.Text = $"把邀请码发给朋友，让大家加入房间吧！{vbCrLf}邀请码：{GetInviteCode()}"
            BtnFinishExit.Text = "关闭"
            BtnFinishPing.ToolTip = "网络延迟"
            BtnFinishCopy.Visibility = Visibility.Visible
            Copy() '立即复制邀请码
            '下边栏
            BtnFinishPort.Visibility = Visibility.Visible
            LabFinishPort.Visibility = Visibility.Visible
            BtnFinishIp.Visibility = Visibility.Collapsed
            LabFinishIp.Visibility = Visibility.Collapsed
            LabFinishPort.Text = ServerPort
        Else
            LabFinishTitle.Text = "已加入房间"
            LabFinishDesc.Text = $"在多人游戏页面的最下方就能找到联机房间！{vbCrLf}注意：使用离线登录时不要手动输入 IP！"
            BtnFinishExit.Text = "离开"
            BtnFinishPing.ToolTip = "与房主的延迟"
            BtnFinishCopy.Visibility = Visibility.Collapsed
            '下边栏
            BtnFinishPort.Visibility = Visibility.Collapsed
            LabFinishPort.Visibility = Visibility.Collapsed
            LabFinishIp.Text = ClientAddress
            BtnFinishIp.Visibility = Visibility.Visible
            LabFinishIp.Visibility = Visibility.Visible
        End If
        Update() '立即刷新
    End Sub

    '===============================
    '  页面 UI
    '===============================

    '退出
    Private Sub BtnFinishExit_Click() Handles BtnFinishExit.Click
        TryExit(False, False)
    End Sub
    ''' <summary>
    ''' 退出联机。
    ''' 返回是否弹出了警告窗口并且玩家选择了取消。
    ''' </summary>
    Public Function TryExit(Silent As Boolean, Closing As Boolean) As Boolean
        If LinkState = LinkStates.Waiting OrElse LinkState = LinkStates.Failed Then Return False
        If Not Silent Then
            If IsServerSide AndAlso PeopleCount > 1 Then
                If MyMsgBox("你确定要关闭联机房间吗？" & vbCrLf & "所有玩家都需要重新输入邀请码才可加入游戏！", "退出联机", "确定", "取消", IsWarn:=True) = 2 Then Return True
            ElseIf Closing Then
                If MyMsgBox(If(IsServerSide, "你确定要关闭联机房间吗？", "你确定要离开联机房间吗？"), "退出联机", "确定", "取消") = 2 Then Return True
            End If
        End If
        StopGuestHeartbeat()
        StopScaffoldServer()
        ChangeState(LinkStates.Waiting)
        Return False
    End Function

    '复制邀请码
    Private Sub Copy() Handles BtnFinishCopy.Click
        '【对齐 PCL CE / HMCL】剪贴板里只放纯大厅编号 U/NNNN-AAAA-SSSS-EEEE，不带任何说明文字。
        '此前复制的是整句"在 PCL 启动器中输入邀请码【...】，即可加入联机房间！"，
        '粘贴到 PCL CE / HMCL 的"粘贴"按钮时无法识别（格式错误），也不符合官方 CopyLobbyId 行为。
        'FixCodeFormat 对纯编号原样处理，PCL2 自身的自动加入不受影响。
        Dim InviteCode As String = GetInviteCode()
        ClipboardSet(InviteCode, False)
        Settings.Set("LinkLastAutoJoinInviteCode", InviteCode)
        Hint("已复制邀请码！", HintType.Green)
    End Sub
    Private Function GetInviteCode() As String
        Return CurrentInviteCode
    End Function

    '复制 IP
    Private Sub BtnFinishIp_MouseLeftButtonUp(sender As Object, e As MouseButtonEventArgs) Handles BtnFinishIp.MouseLeftButtonUp
        ClipboardSet(ClientAddress, False)
        Hint("已复制服务器地址！", HintType.Green)
    End Sub

#End Region

    '===============================
    '  后端
    '===============================

    ''' <summary>
    ''' EasyTier 所在的文件夹路径，以 \ 结尾。
    ''' </summary>
    Private PathEasyTier As String = Paths.AppDataThenName & "EasyTier\"
    ''' <summary>
    ''' 当前是服务端还是客户端。
    ''' </summary>
    Private IsServerSide As Boolean
    ''' <summary>
    ''' 服务端映射前的端口号。
    ''' </summary>
    Private ServerPort As Integer
    ''' <summary>
    ''' 客户端映射后的端口号。
    ''' </summary>
    Private ClientPort As Integer
    ''' <summary>
    ''' RPC 端口号。
    ''' </summary>
    Private RPCPort As Integer
    ''' <summary>
    ''' 在客户端映射后的地址。
    ''' 除非已作为客户端启动 EasyTier，否则一直为 Nothing。
    ''' </summary>
    Private ClientAddress As String = Nothing
    'Terracotta / 陶瓦联机：访客心跳（成员注册）所需状态
    '房主侧的成员列表由访客周期发送的 ("c","player_ping") 维护；不发则房主永远只显示自己。
    Private GuestMachineId As String = Guid.NewGuid().ToString()
    Private GuestScaffoldPort As Integer = 0
    Private GuestHeartbeatActive As Boolean = False
    '访客心跳长连接（对齐官方 ScaffoldingClient：一条 TCP 连接持续复用，而非每轮新建短连接）。
    '关键：HMCL / PCL CE 房主按连接生命周期维护成员；短连接发完即断会导致本机被立即移除（成员列表看不到 PCL2），
    '且频繁建连/断连会造成房主端状态抖动，连累其他访客加入。
    Private GuestHeartClient As TcpClient = Nothing
    Private GuestHeartStream As NetworkStream = Nothing
    '访客 MC 端口转发修正所需状态（短连接查询失败时，用长连接补查 server_port 后重建转发）
    Private GuestHostIp As String = "10.114.51.41"
    Private GuestRpcPort As Integer = 0
    Private GuestClientPort As Integer = 0
    Private GuestMcPortConfirmed As Boolean = False
    '房主侧 Scaffolding 服务端（Terracotta / 陶瓦联机）：让 HMCL / PCL CE 等标准访客能加入本房间并显示成员
    Private ScaffoldServerListeners As New List(Of System.Net.Sockets.TcpListener)()
    Private ScaffoldServerThreads As New List(Of System.Threading.Thread)()
    Private ScaffoldServerActive As Boolean = False
    Private ScaffoldServerMcPort As Integer = 0
    Private ReadOnly ScaffoldMembers As New Dictionary(Of String, ScaffoldMember)()
    Private ReadOnly ScaffoldMembersLock As New Object()
    Private GuestPingTimer As Threading.Timer = Nothing
    ''' <summary>
    ''' 发现节点的 ID。
    ''' 若必须设定自定义节点则为 -2；若等待选择则为 -1；选择回退节点则为 0；否则为对应节点的 ID。
    ''' </summary>
    Private DiscoverNodeID As Integer = -1
    ''' <summary>
    ''' 网络信息。
    ''' </summary>
    Private NetworkName As String, NetworkSecret As String
    '当前生成的 Terracotta / Scaffolding 邀请码（U/NNNN-NNNN-SSSS-SSSS）
    Private CurrentInviteCode As String = ""

#Region "加载"

    Private WithEvents LinkLoader As New LoaderCombo(Of Integer)("联机", {
        New LoaderTask(Of Integer, Integer)("获取配置", AddressOf InitConfig) With {.ProgressWeight = 8},
        New LoaderTask(Of Integer, List(Of NetFile))("准备下载联机模块", AddressOf InitPrepareDownload) With {.ProgressWeight = 2},
        New LoaderDownload("下载联机模块", New List(Of NetFile)) With {.ProgressWeight = 40},
        New LoaderTask(Of Integer, Integer)("启动联机模块", AddressOf InitLaunch) With {.ProgressWeight = 50}
    })

    '1. 获取服务器配置
    Private Sub InitConfig(Task As LoaderTask(Of Integer, Integer))
        UpdateLoadingPage("正在准备联机模块……", "准备联机模块")
        If VersionBranchMain = "Official" Then
            ServerLoader.WaitForExit(LoaderToSyncProgress:=Task)
            If ServerConfig Is Nothing Then Throw New Exception("无法从服务器获取配置")
            '检查是否已禁用联机功能
            Dim DisableReason = ServerConfig("Link")?("DisableReason2")?.ToString
            If Not String.IsNullOrEmpty(DisableReason) Then Throw New Exception("$" & DisableReason) 'TODO: 可能不会显示错误原因？
            If CType(ServerConfig("Link"), JObject).ContainsKey("MinVersionCode") AndAlso
               VersionCode < ServerConfig("Link")("MinVersionCode").ToObject(Of Integer) Then
                Throw New Exception("$你的 PCL 版本太老了，请在更新 PCL 之后再联机！")
            End If
        Else
            '开源版：无官方服务器配置（ServerConfig 已禁用），使用内置写死的联机模块配置代替。
            '若需更高保真度，可把官方 PCL 缓存中的 ServerConfig("Link") JSON 粘贴到下方覆盖本对象。
            '注意：EasyTierVersion 与 Downloads 中的版本需同步更新。
            '⭐ 版本按【角色】区分（2026-11-21 实测最终定稿，解释了一切"单向兼容"现象）：
            '   房主 = EasyTier 2.5.0；访客 = EasyTier 2.6.4。
            '证据链（用户亲测 + PCL2 实际日志 bin/PCL/Log1.txt）：
            '  · 房主 2.5.0：毕业照里 PCL2 房主(2.5.0) 被 PCL CE 访客(2.6.4) 与 Terracotta 访客(2.5.0-terracotta.2) 同时连入成功 → 房主用 2.5.0 通吃。
            '  · 访客 2.6.4：连【同一个】HMCL 房主(terracotta.2)，PCL CE 访客(2.6.4) 能连，而 PCL2 访客(2.5.0) 握手被 RST(10054) → 唯一变量是访客版本 → 访客必须用 2.6.4。
            '  · PCL CE 2.15.1 全局只用 2.6.4，所以"访客强、房主弱"（HMCL 访客连不上 PCL CE 房主）；PCL2 此前全局只用 2.5.0，所以"房主强、访客弱"。按角色分版本即可两头都通。
            '版本号：房主 20261116(对应2.5.0)、访客 20261121(对应2.6.4)。两个数值不同，配合 InitPrepareDownload 的 <> 判断，切换角色会自动重下对应版本并覆盖 exe。
            Dim ETVer As String = If(IsServerSide, "2.5.0", "2.6.4")
            Dim ETVerCode As Integer = If(IsServerSide, 20261116, 20261121)
            CurrentEasyTierVer = ETVer
            Logger.Info($"EasyTier 角色版本决策：{(If(IsServerSide, "房主", "访客"))} -> {ETVer} (code {ETVerCode})")
            ServerConfig = New JObject From {
                {"Link", New JObject From {
                    {"EasyTierVersion", ETVerCode},
                    {"Downloads", New JArray From {
                        "https://ghproxy.net/https://github.com/EasyTier/EasyTier/releases/download/v" & ETVer & "/easytier-windows-{arch}-v" & ETVer & ".zip",
                        "https://gh.idayer.com/https://github.com/EasyTier/EasyTier/releases/download/v" & ETVer & "/easytier-windows-{arch}-v" & ETVer & ".zip",
                        "https://github.com/EasyTier/EasyTier/releases/download/v" & ETVer & "/easytier-windows-{arch}-v" & ETVer & ".zip"}},
                    {"Argument", "--no-tun --enable-kcp-proxy --compression=zstd --multi-thread"},
                    {"DiscoverPeerId", 94},
                    {"DiscoverPeer", "tcp://public.easytier.top:11010"},
                    {"PeersBlackList", New JArray()},
                    {"RandomPeer", 1},
                    {"Peers", New JArray()},
                    {"EnableForcedPeer", True},
                    {"MandatoryPeers", New JArray From {
                        "tcp://public.easytier.top:11010",
                        "udp://public.easytier.top:11010"}}}}}
        End If
    End Sub

    '2. 获取需要下载的文件
    Private ServerVersion As Integer
    Private ZipName As String '联机模块压缩包文件名（带版本号），供下载与解压两阶段共用
    '当前角色实际使用的 EasyTier 版本（房主 2.5.0 / 访客 2.6.4），由 InitConfig 赋值，供客户端标识使用
    Private CurrentEasyTierVer As String = "2.5.0"
    '联机协议客户端标识（vendor）：格式 = 启动器版本, EasyTier v联机版本-陶瓦联机
    '对齐 PCL CE / Terracotta 在大厅成员列表里显示的 "Terracotta 0.4.2, EasyTier v2.5.0-terracotta.2" 格式
    Private ReadOnly Property LobbyVendor As String
        Get
            Return $"PCL2 {VersionBaseName}, EasyTier v{CurrentEasyTierVer}-陶瓦联机"
        End Get
    End Property
    Private Sub InitPrepareDownload(Task As LoaderTask(Of Integer, List(Of NetFile)))
        '获取 CPU 架构
        UpdateLoadingPage("正在获取 CPU 架构……", "获取 CPU 架构")
        Dim Architecture As String = GetType(String).Assembly.GetName().ProcessorArchitecture
        Select Case Architecture
            Case ProcessorArchitecture.X86
                Architecture = "i686"
            Case ProcessorArchitecture.Amd64
                Architecture = "x86_64"
            Case ProcessorArchitecture.Arm
                Architecture = "arm64"
            Case Else
                Logger.Warn($"CPU 是不支持的 {Architecture} 架构，这可能会导致联机模块无法启动！")
                Architecture = "arm64"
        End Select
        Logger.Info($"CPU 架构：{Architecture}")
        Telemetry("联机开始")
        '检查 EasyTier 版本
        UpdateLoadingPage("正在检查联机模块版本……", "检查联机模块版本")
        If Not (FileUtils.Exists(PathEasyTier & "联机模块 CLI.exe") AndAlso FileUtils.Exists(PathEasyTier & "联机模块.exe") AndAlso
                FileUtils.Exists(PathEasyTier & "Packet.dll")) Then
            Settings.Set("LinkEasyTierVersion", -1)
        End If
        Dim LocalVersion As Integer = Settings.Get(Of Integer)("LinkEasyTierVersion")
        ServerVersion = ServerConfig("Link")("EasyTierVersion")
        Dim RequiredFiles As New List(Of NetFile)
        Logger.Info($"EasyTier 本地版本：{LocalVersion}，需求版本：{ServerVersion}")
        '房主(2.5.0/code 20261116) 与访客(2.6.4/code 20260117) 用不同版本：版本号不再单调增长，
        '必须用 <> 判断（本地版本与目标版本不同就重下覆盖），不能用 <，否则切到访客时版本号变小会被误判为已最新。
        ZipName = "EasyTier-" & ServerVersion.ToString() & ".zip"
        Dim ZipReady As Boolean = System.IO.File.Exists(PathEasyTier & ZipName) AndAlso
                                  New System.IO.FileInfo(PathEasyTier & ZipName).Length >= 1024 * 1024 * 2
        If LocalVersion <> ServerVersion AndAlso Not ZipReady Then
            RequiredFiles.Add(New NetFile(
                ServerConfig("Link")("Downloads").Select(Function(UrlEntry) UrlEntry.ToString.Replace("{arch}", Architecture)),
                PathEasyTier & ZipName,
                New FileChecker With {.MinSize = 1024 * 1024 * 2}))
        End If
        '开始下载
        UpdateLoadingPage("正在下载联机模块……", "下载联机模块")
        Task.Output = RequiredFiles
    End Sub

    '3. 启动联机模块
    Private Sub InitLaunch(Task As LoaderTask(Of Integer, Integer))
        '解压文件
        UpdateLoadingPage("正在解压联机模块……", "解压联机模块")
        ZipName = "EasyTier-" & ServerVersion.ToString() & ".zip"
        If FileUtils.Exists(PathEasyTier & ZipName) Then
            '版本切换（房主2.5.0 <-> 访客2.6.4）时，先删除旧的已重命名 exe，避免 FileUtils.Move 因目标已存在而失败、
            '导致实际运行的仍是旧版本二进制（版本号 key 却已更新）——这是跨版本切换能否真正生效的关键。
            FileUtils.Delete(PathEasyTier & "联机模块.exe")
            FileUtils.Delete(PathEasyTier & "联机模块 CLI.exe")
            FileUtils.Delete(PathEasyTier & "easytier-core.exe")
            FileUtils.Delete(PathEasyTier & "easytier-cli.exe")
            '解压
            Dim ExtractPath As String = RequestTaskTempFolder()
            FileUtils.ExtractToDirectory(PathEasyTier & ZipName, ExtractPath)
            'GitHub 的 EasyTier 压缩包可能是扁平结构（exe 在根目录）或含顶层文件夹，两种都兼容
            Dim SubDirs = DirectoryUtils.EnumerateDirectories(ExtractPath, True).ToList()
            Dim SourceDir As String = If(SubDirs.Count > 0, SubDirs.First, ExtractPath)
            DirectoryUtils.Copy(SourceDir, PathEasyTier)
            '重命名
            FileUtils.Move(PathEasyTier & "easytier-core.exe", PathEasyTier & "联机模块.exe")
            FileUtils.Move(PathEasyTier & "easytier-cli.exe", PathEasyTier & "联机模块 CLI.exe")
            '清理
            FileUtils.Delete(PathEasyTier & ZipName)
            Settings.Set("LinkEasyTierVersion", ServerVersion)
        End If
        Task.Progress = 0.07
        '获取节点列表
        UpdateLoadingPage("正在获取节点列表……", "获取节点列表")
        Dim RawPeers As List(Of String)
        Dim CustomPeers As String = Settings.Get(Of String)("LinkCustomPeer")
        If String.IsNullOrWhiteSpace(CustomPeers) Then
            If DiscoverNodeID = -2 AndAlso Not IsServerSide Then
                Panic("未填写自定义节点设置", $"$你必须在 {vbLQ}自定义节点{vbRQ} 设置中填写与房主相同的内容，{vbCrLf}才能进入该房间！")
                Return
            End If
            RawPeers = GetTargetPeers()
        Else
            If DiscoverNodeID <> -2 AndAlso Not IsServerSide Then Hint("房主可能没有使用自定义节点设置，请确认你们的自定义节点设置是否一致！")
            RawPeers = CustomPeers.Split("，,".ToCharArray).Select(Function(p) p.Trim).Where(Function(p) Not String.IsNullOrEmpty(p)).ToList()
            Logger.Info($"使用自定义节点：{CustomPeers}")
        End If
        Task.Progress = 0.13
        '获取空闲端口
        UpdateLoadingPage("正在启动联机模块……", "启动联机模块")
        Dim FreePorts = FindFreePorts(6, ServerPort)
        ClientPort = FreePorts(0)
        RPCPort = FreePorts(1)
        Dim ListenersPort As Integer = FreePorts(2) '它会占用【当前、当前 +1、当前 +2】共三个端口
        '获取启动参数（基础参数来自在线配置：--no-tun --enable-kcp-proxy --compression=zstd --multi-thread 等）
        Dim Arguments As String = ServerConfig("Link")("Argument")
        'Terracotta / 陶瓦联机：严格对齐 PCL CE / PCL.Core 官方实现（对照 HMCL / PCL CE 源码得出）。
        '关键修正：
        '1) 房主与访客都「永远 --no-tun」——不创建虚拟网卡、不需要管理员，靠 EasyTier 子网代理路由到虚拟 IP。
        '2) 房主虚拟 IP 固定 10.114.51.41（官方 HostIp），而不是旧版 10.144.144.1。
        '3) 房主 hostname 固定 scaffolding-mc-server-{随机Scaffold端口}，访客据此自动发现房主。
        '4) 必须显式 --encryption-algorithm aes-gcm，否则不同 EasyTier 版本默认加密不一致会「静默连不上」。
        '5) 房主/访客均 -l tcp://0.0.0.0:0 -l udp://0.0.0.0:0；房主白名单开放 Scaffold 端口(收发) + MC 端口(收发)。
        '6) 启用 --enable-quic-proxy / --p2p-only，并追加官方回退节点（提高 NAT 穿透成功率）。
        '注意：不再需要管理员权限，因此已删除 IsRunningAsAdmin 检查。
        '对齐 PCL CE 2.15.1 _BuildProcessAsync：协议偏好(0=TCP/1=UDP)、对称NAT端口猜测、IPv6、最低延迟均由设置页控制。
        Dim ProtocolPref As Integer = Settings.Get(Of Integer)("LinkProtocolPreference")
        Arguments += $" --default-protocol {If(ProtocolPref = 1, "udp", "tcp")} --encryption-algorithm aes-gcm --enable-quic-proxy --p2p-only"
        'PCL CE：!TryPunchSym 加 disable-sys-hole-punching；!EnableIPv6 加 disable-ipv6（默认两者都开，故默认不加）
        If Not Settings.Get(Of Boolean)("LinkTryPunchSym") Then Arguments += " --disable-sys-hole-punching"
        If Not Settings.Get(Of Boolean)("LinkEnableIPv6") Then Arguments += " --disable-ipv6"
        Arguments += $" --network-name={NetworkName} --network-secret={NetworkSecret} -l tcp://0.0.0.0:0 -l udp://0.0.0.0:0 --rpc-portal 127.0.0.1:{RPCPort} --private-mode true"
        'Terracotta / 陶瓦联机：房主用独立 Scaffold 端口承载 Scaffolding 服务端（与真实 MC 端口分离），
        '真实 MC 端口由本机 Scaffolding 服务端在 Scaffold 端口上动态返回。访客据此自动发现房主。
        Dim ScaffoldDiscoveryPort = FreePorts(5)
        If IsServerSide Then
            '房主：虚拟 IP 10.114.51.41；hostname 携带 Scaffold 端口（标准格式 scaffolding-mc-server-{port}）。
            '白名单需「重复写」分别开放 Scaffold 端口与 MC 端口的 TCP/UDP（EasyTier 不接受逗号多端口）。
            'Scaffolding 服务端仅监听 127.0.0.1:ScaffoldDiscoveryPort，访客经 EasyTier 端口转发到达 10.114.51.41:ScaffoldDiscoveryPort 即被路由到本机回环监听。
            Arguments += $" -i 10.114.51.41 --hostname=scaffolding-mc-server-{ScaffoldDiscoveryPort} --tcp-whitelist={ScaffoldDiscoveryPort} --udp-whitelist={ScaffoldDiscoveryPort} --tcp-whitelist={ServerPort} --udp-whitelist={ServerPort}"
        Else
            '访客：使用 DHCP 自动获取虚拟网 IP；Scaffold 端口转发在连上房主后动态添加
            Arguments += $" -d --hostname={Guid.NewGuid().ToString()} --tcp-whitelist=0 --udp-whitelist=0"
        End If
        For Each Peer As String In RawPeers
            Arguments += $" -p=""{Peer}"""
        Next
        '官方回退节点（PCL.Core EasyTierEntity._fallbackNodeLinks），无论如何都追加
        Arguments += " -p=""tcp://public.easytier.top:11010"" -p=""tcp://public2.easytier.cn:54321"" -p=""https://etnode.zkitefly.eu.org/node1"" -p=""https://etnode.zkitefly.eu.org/node2"""
        '最低延迟路径：优先读新设置项 LinkLatencyFirst；兼容旧项 LinkLatencyMode（任一开启即生效）
        If Settings.Get(Of Boolean)("LinkLatencyFirst") OrElse Settings.Get(Of Integer)("LinkLatencyMode") = 1 Then Arguments += " --latency-first"
        '启动进程
        ProcessStart(Arguments)
        Task.Progress = 0.15
        '等待连接
        Dim TimeoutCounter As Integer = 0
        Do
            Thread.Sleep(500) '为避免还没启动好先跑 CLI 了，先等半秒
            '刷新信息
            CheckCrash()
            RefreshPeerLoader.WaitForExit(IsForceRestart:=True)
            '查找目标节点
            Dim Ping = GetPeerPing()
            If Ping > 0 Then
                Logger.Info($"已与目标建立连接，当前 Ping 为 {Ping:0.0}ms")
                Telemetry("联机成功", "Server", IsServerSide, "NAT", NATType)
                Exit Do '退出循环
            End If
            '更新进度
            Dim LastProgress = Task.Progress
            Dim PeerCount As Integer = If(Peers Is Nothing, -1, Peers.Where(Function(p) p.Ping > 0).Count)
            Select Case PeerCount
                Case -1 'CLI 无返回
                    Task.Progress = (Task.Progress + 0.02).Clamp(0.15, 0.25)
                Case 0 'CLI 有返回，但未连接到任何节点
                    UpdateLoadingPage("正在连接到节点……", "连接节点")
                    Task.Progress = (Task.Progress + 0.02).Clamp(If(IsServerSide, 0.5, 0.3), If(IsServerSide, 0.95, 0.5))
                Case Else '已连接到节点，但未连接到房主
                    UpdateLoadingPage("正在连接到房主……", "连接房主")
                    Task.Progress = (Task.Progress + 0.02).Clamp(Math.Min(0.45 + PeerCount * 0.05, 0.65), 0.95)
            End Select
            '超时判定
            If LastProgress <> Task.Progress Then
                TimeoutCounter = 0
            ElseIf TimeoutCounter < 30 * 2 Then
                TimeoutCounter += 1
            Else '进度停滞超过 30s
                Select Case PeerCount
                    Case -1 'CLI 无返回
                        Panic("无法启动联机模块", "近期日志：" & vbCrLf & LogHistory.Join(vbCrLf))
                    Case 0 'CLI 有返回，但未连接到任何节点
                        Panic("无法连接到节点", $"请检查你的网络环境是否良好。")
                    Case Else '已连接到节点，但未连接到房主
                        Panic("无法连接到房主", $"可能的原因：{vbCrLf}- 你或者房主的网络环境不佳{vbCrLf}- 房主已关闭房间{vbCrLf}- 邀请码输错了")
                End Select
            End If
        Loop Until Task.IsCanceled
        If Task.IsCanceled Then Throw New OperationCanceledException
        '等待连接稳定，最多 5s
        If IsServerSide Then
            '房主：启动 Scaffolding 服务端，使 HMCL / PCL CE 等标准 Terracotta 访客能加入并显示成员
            StartScaffoldServer(ScaffoldDiscoveryPort, ServerPort)
            Return
        End If
        '访客：连上房主后，从其 hostname（scaffolding-mc-server-{port}）发现端口并动态添加 localhost 端口转发
        If Not IsServerSide Then
            Dim HostPeer = If(Peers, New List(Of Peer)).FirstOrDefault(Function(p) p.Type = Peer.Types.Server AndAlso p.Ping > 0)
            If HostPeer Is Nothing OrElse Not HostPeer.Name.StartsWithF("scaffolding-mc-server-") Then
                Panic("无法连接到房主", $"可能的原因：{vbCrLf}- 你或者房主的网络环境不佳{vbCrLf}- 房主已关闭房间{vbCrLf}- 邀请码输错了")
                Return
            End If
            Dim PortText = HostPeer.Name.Substring("scaffolding-mc-server-".Length)
            Dim DiscoveryPort As Integer
            If Not Integer.TryParse(PortText, DiscoveryPort) OrElse DiscoveryPort <= 1024 OrElse DiscoveryPort > 65535 Then
                Panic("无法连接到房主", "房主发现端口异常，请让房主重新创建房间！")
                Return
            End If
            '【关键根因 11-21】房主的虚拟 IP 必须从其 peer 信息的 ipv4 字段动态读取，不能硬编码 10.114.51.41。
            '官方 PCL CE ScaffoldingFactory.CreateClientAsync 里是 AddPortForwardAsync(hostInfo.Ip, scfPort)，
            '而 hostInfo.Ip = info.Ipv4（ETPeerInfo）。HMCL 等房主的实际虚拟 IP 未必是 10.114.51.41，
            '硬编码会把流量发到错误地址 → 读响应时被 RST(10054) → player_ping 注册失败（房主列表"没有 PCL"）。
            Dim HostIp As String = If(String.IsNullOrWhiteSpace(HostPeer.Ipv4), "10.114.51.41", HostPeer.Ipv4)
            Logger.Info($"房主虚拟 IP（来自 peer.ipv4）：{HostIp}；发现端口 {DiscoveryPort}")
            'Terracotta / 陶瓦联机：真实 MC 端口不写在 hostname 中，而由房主通过 Scaffolding 协议在发现端口上动态提供。
            '先建立 localhost -> 房主发现端口 的 TCP 转发，再发 Scaffolding 请求查询真实 MC 端口。
            Dim ScaffoldLocalPort = FreePorts(5)
            RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add tcp 127.0.0.1:{ScaffoldLocalPort} {HostIp}:{DiscoveryPort}")
            RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add udp 127.0.0.1:{ScaffoldLocalPort} {HostIp}:{DiscoveryPort}")
            RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add tcp [::]:{ScaffoldLocalPort} {HostIp}:{DiscoveryPort}")
            RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add udp [::]:{ScaffoldLocalPort} {HostIp}:{DiscoveryPort}")
            Dim McPort As Integer? = QueryTerracottaMcPort(ScaffoldLocalPort)
            If McPort Is Nothing OrElse McPort < 1 OrElse McPort > 65535 Then
                '【11-21 修正】回退值绝不能用 DiscoveryPort——那是房主 Scaffolding 服务端端口，
                'MC 连过去会被当成 Scaffolding 帧解析而拒绝，表现为游戏里"连接中断"。
                '改用多次重试 + 最后回退 25565（MC 局域网默认端口）。
                Logger.Warn($"首次 server_port 查询失败，重试 2 次…（发现端口 {DiscoveryPort} 不可作 MC 端口）")
                McPort = QueryTerracottaMcPort(ScaffoldLocalPort)
                If McPort Is Nothing OrElse McPort < 1 OrElse McPort > 65535 Then
                    McPort = QueryTerracottaMcPort(ScaffoldLocalPort)
                End If
                If McPort Is Nothing OrElse McPort < 1 OrElse McPort > 65535 Then
                    McPort = 25565
                    Logger.Warn("server_port 多次查询失败，最终回退 MC 默认端口 25565")
                Else
                    Logger.Info($"server_port 重试成功，MC 端口 {McPort.Value}")
                End If
            End If
            Logger.Info($"MC 端口确定：{McPort.Value}（将用于 localhost 转发；发现端口 {DiscoveryPort}）")
            ServerPort = McPort.Value
            ClientAddress = $"localhost:{ClientPort}"
            '记录到成员字段，供长连接补查 server_port 后重建正确转发用
            GuestHostIp = HostIp
            GuestRpcPort = RPCPort
            GuestClientPort = ClientPort
            GuestMcPortConfirmed = Not (McPort.Value = DiscoveryPort OrElse McPort.Value = 25565)
            Try
                RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add tcp 127.0.0.1:{ClientPort} {HostIp}:{ServerPort}")
                RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add udp 127.0.0.1:{ClientPort} {HostIp}:{ServerPort}")
                RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add tcp [::]:{ClientPort} {HostIp}:{ServerPort}")
                RunEasyTierCli($"-p 127.0.0.1:{RPCPort} port-forward add udp [::]:{ClientPort} {HostIp}:{ServerPort}")
                Logger.Info($"已为访客添加端口转发 localhost:{ClientPort} → {HostIp}:{ServerPort}（发现端口 {DiscoveryPort}）")
            Catch ex As Exception
                Logger.Warn(ex, "动态添加端口转发失败")
            End Try
            '启动访客心跳：向房主发送 player_ping，使其成员列表显示本机（PCL CE / HMCL 房主侧能看到 PCL2 成员）
            StartGuestHeartbeat(ScaffoldLocalPort)
        End If
        UpdateLoadingPage("连接优化中……", "优化连接")
        Task.Progress = 0.999
        For i = 1 To 50
            Dim Server = GetTargetPeer()
            If Server IsNot Nothing AndAlso Not Server.Relay AndAlso Server.Ping < 100 Then Return '结束
            If Task.IsCanceled Then Throw New OperationCanceledException
            Thread.Sleep(100)
        Next
    End Sub
    ''' <summary>
    ''' 从在线配置和 API 获取需要连接的节点列表，并更新发现节点 ID。
    ''' 根据发现节点 ID，会有以下行为变化：
    '''   -1：作为房主，根据负载均衡选择一个发现节点。
    '''   0：作为加入者，但邀请码未提供发现节点 ID，使用回退发现节点。
    '''   >0：作为加入者，根据 ID 选择对应的发现节点；如果没有，使用回退发现节点。
    ''' </summary>
    Private Function GetTargetPeers() As List(Of String)
        '使用 Terracotta（HMCL / PCL CE 陶瓦联机）的中继节点。
        '关键：easytier-core 的 -p 只支持 tcp/udp/ws/wss/quic/faketcp 等协议，不支持 http(s) 直连，
        '  因此必须先从 etnode 注册表（HTTP）拉取“当前在线中继的真实 peer 地址”，再喂给 -p —— 这也是 HMCL 陶瓦联机的做法。
        '  直接把 https://etnode… 当 -p 传会被 easytier 忽略，导致“无法连接到节点”。
        Dim Result As New List(Of String)
        For Each Url In New String() {"https://etnode.zkitefly.eu.org/node1", "https://etnode.zkitefly.eu.org/node2"}
            Try
                Dim Req = CType(System.Net.WebRequest.Create(Url), System.Net.HttpWebRequest)
                Req.Method = "GET"
                Req.Timeout = 8000
                Req.ReadWriteTimeout = 8000
                Req.UserAgent = "PCL2"
                Using Resp = CType(Req.GetResponse(), System.Net.HttpWebResponse)
                    Using SR = New IO.StreamReader(Resp.GetResponseStream())
                        Dim Body = SR.ReadToEnd().Trim()
                        For Each Line In Body.Split(New String() {vbCrLf, vbLf, vbCr}, StringSplitOptions.RemoveEmptyEntries)
                            Dim Peer = Line.Trim()
                            If Peer.Length > 0 AndAlso
                               (Peer.StartsWithF("tcp://") OrElse Peer.StartsWithF("udp://") OrElse
                                Peer.StartsWithF("ws://") OrElse Peer.StartsWithF("wss://") OrElse
                                Peer.StartsWithF("quic://") OrElse Peer.StartsWithF("faketcp://") OrElse
                                Peer.StartsWithF("ring://") OrElse Peer.StartsWithF("wg://")) Then
                                Result.Add(Peer)
                            End If
                        Next
                    End Using
                End Using
                Logger.Info("已从 Terracotta 节点注册表获取中继：" & Url & " -> " & Result.LastOrDefault())
            Catch ex As Exception
                Logger.Warn(ex, "获取 Terracotta 节点注册表失败（" & Url & "），将回退到公共节点")
            End Try
        Next
        '兜底：EasyTier 公共共享节点（部分网络下可能不可达，但作为补充仍保留）
        Result.Add("tcp://public.easytier.top:11010")
        Result.Add("tcp://public2.easytier.cn:54321")
        '去重后返回
        Return Result.Distinct().ToList()
    End Function

#End Region

#Region "进程与日志"

    ''' <summary>
    ''' EasyTier Core 进程。
    ''' </summary>
    Private Shared ProcessCore As Process
    Private Shared ProcessOutputHandle As AutoResetEvent, ProcessErrorHandle As AutoResetEvent

    ''' <summary>
    ''' 若程序正在运行，则结束程序进程。
    ''' 即使失败也不会抛出异常。
    ''' </summary>
    Public Shared Sub ProcessStop()
        Try
            '【PCL TB】只结束自身启动的联机模块，不按进程名遍历杀进程，避免误杀其他多开实例的模块
            '关闭由自身启动的进程
            If ProcessCore IsNot Nothing AndAlso Not ProcessCore.HasExited Then
                Logger.Info($"停止所启动的联机模块，PID：{ProcessCore.Id}")
                ProcessCore.Kill()
                ProcessCore.Close()
                ProcessCore = Nothing
            End If
            '释放资源
            ProcessOutputHandle?.Dispose()
            ProcessErrorHandle?.Dispose()
        Catch ex As Exception
            Logger.Warn(ex, "停止联机模块失败")
        End Try
    End Sub
    ''' <summary>
    ''' 出现意外错误，给出错误信息并结束联机。
    ''' </summary>
    Private Sub Panic(Brief As String, Detail As String)
        '常见原因分析
        If Detail.Contains("failed to listen on ") Then
            Detail = $"监听端口失败。{vbCrLf}请点击重试，如果还是出现此错误，可以重启电脑解决。{vbCrLf}{vbCrLf}{Detail}"
        End If
        '显示信息
        If LinkState = LinkStates.Loading Then
            FailReason = Brief
            LinkLoader.Failed(New Exception(Detail))
        Else
            MyMsgBox(Detail, "联机出错：" & Brief, IsWarn:=True)
            ChangeState(LinkStates.Waiting)
            Telemetry("联机失败", "Exception", FilterUserName(Brief & "：" & Detail, "*"))
        End If
    End Sub

    ''' <summary>
    ''' 启动进程。
    ''' </summary>
    Private Sub ProcessStart(Arguments As String)
        Dim Info = New ProcessStartInfo With {
            .FileName = PathEasyTier & "联机模块.exe",
            .Arguments = Arguments,
            .UseShellExecute = False,
            .CreateNoWindow = True,
            .RedirectStandardError = True,
            .RedirectStandardOutput = True,
            .StandardOutputEncoding = Encoding.UTF8,
            .StandardErrorEncoding = Encoding.UTF8
        }
        Logger.Info($"正在启动 EasyTier：{Arguments}")
        ProcessCore = New Process With {.StartInfo = Info}
        Dim LogLineHandler =
        Sub(sender As Object, e As DataReceivedEventArgs, Handle As AutoResetEvent)
            Try
                If e.Data Is Nothing Then
                    Handle.[Set]()
                    Return
                End If
                ProcessLogLine(e.Data)
            Catch unused As ObjectDisposedException
            Catch ex As Exception
                Logger.Warn(ex, "读取 EasyTier 信息失败")
            End Try
        End Sub
        ProcessOutputHandle = New AutoResetEvent(False)
        AddHandler ProcessCore.OutputDataReceived, Sub(sender, e) LogLineHandler(sender, e, ProcessOutputHandle)
        ProcessErrorHandle = New AutoResetEvent(False)
        AddHandler ProcessCore.ErrorDataReceived, Sub(sender, e) LogLineHandler(sender, e, ProcessErrorHandle)
        ProcessCore.Start()
        ProcessCore.BeginOutputReadLine()
        ProcessCore.BeginErrorReadLine()
    End Sub
    Private Sub ProcessLogLine(Line As String)
        'CLI 输出调试开关：开启时记录全部 EasyTier CLI 行；关闭时只保留关键事件，避免日志爆炸。
        If Settings.Get(Of Boolean)("LinkEnableCliOutput") Then Logger.Info(Line)
        LogHistory.Enqueue(Line)
        If LogHistory.Count >= 10 Then LogHistory.Dequeue()
        '检查日志内容
        If Line.ContainsIgnoreCase("new peer connection added") Then
            Logger.Warn($"已建立连接：{If(Line.RegexSeek("(?<=remote_addr.+?"")[^""}]{3,}"), Line)}")
            Update()
        ElseIf Line.ContainsIgnoreCase("peer connection removed") Then
            Logger.Warn($"已断开连接：{If(Line.RegexSeek("(?<=remote_addr.+?"")[^""}]{3,}"), Line)}")
            Update()
        End If
    End Sub
    Private LogHistory As New Queue(Of String)(10)

#End Region

#Region "CLI 节点信息获取"

    '运行联机模块 CLI（easytier-cli）并捕获标准输出。
    '用于查询已连接节点、在运行时动态添加端口转发。
    '注：开源版原 StartProcessAndGetOutput 助手已被剥离，此处自行实现。
    Private Function RunEasyTierCli(Args As String) As String
        Try
            Dim Info = New ProcessStartInfo With {
                .FileName = PathEasyTier & "联机模块 CLI.exe",
                .Arguments = Args,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True,
                .StandardOutputEncoding = Encoding.UTF8,
                .StandardErrorEncoding = Encoding.UTF8
            }
            Dim P = Process.Start(Info)
            If P Is Nothing Then Return ""
            Dim Out As String = P.StandardOutput.ReadToEnd()
            If Not P.WaitForExit(5000) Then
                Try : P.Kill() : Catch : End Try
            End If
            Return Out
        Catch ex As Exception
            Logger.Warn(ex, "运行联机模块 CLI 失败：" & Args)
            Return ""
        End Try
    End Function

    '向房主发现端口查询真实 Minecraft 端口（Terracotta / 陶瓦联机 Scaffolding 协议）。成功返回端口号，失败返回 Nothing。
    '【对齐 PCL CE 2.15.1 官方 ScaffoldingClient.ConnectAsync 流程，逐字节核对，不再自造请求】
    '官方访客连接后第一条且唯一的握手请求就是 c:player_ping —— 从不发送 c:ping / c:protocols。
    '此前 PCL2 把带自定义 16 字节指纹的 c:ping 当第一个请求发送，官方房主根本不处理该请求 →
    'ReadExact 读响应超时抛 IOException → 整个函数被 Catch → 后面的 player_ping 与 server_port 全部跳过 →
    '房主永远收不到 PCL2 注册（成员列表“没有 pcl”），且异常连接可能干扰其他访客加入。日志已证实此链路。
    '现改为：连接后先发 player_ping 注册（对齐官方握手），成功后再发 server_port 查询 MC 端口。
    Private Function QueryTerracottaMcPort(LocalPort As Integer) As Integer?
        Try
            Using Client As New TcpClient()
                Client.SendTimeout = 15000
                '官方 Terracotta 中继延迟可能高达 1000ms（实测日志 Ping=1000ms），5 秒读超时过短，提到 30 秒
                Client.ReceiveTimeout = 30000
                Client.Connect("127.0.0.1", LocalPort)
                Using Stream = Client.GetStream()
                    '第一步（=官方握手）：player_ping 注册本机到房主成员列表。此请求失败必须视作注册失败。
                    Dim Reg = SendScaffoldingRequest(Stream, "c", "player_ping", Text.Encoding.UTF8.GetBytes(PlayerPingJson()))
                    If Reg Is Nothing Then
                        Logger.Warn("Terracotta: 首次 player_ping 注册无响应（成员列表可能不显示本机）")
                    Else
                        Logger.Info("Terracotta: 首次 player_ping 注册成功")
                    End If
                    '第二步：查询真实 MC 端口（对齐官方 LobbyController 中 player_ping 成功后的 GetServerPortRequest）
                    Dim PortResp = SendScaffoldingRequest(Stream, "c", "server_port", New Byte() {})
                    If PortResp Is Nothing OrElse PortResp.Length <> 2 Then
                        Logger.Warn("Terracotta: server_port 无响应或格式错误（房主未提供真实 MC 端口）")
                        Return Nothing
                    End If
                    Dim McPortVal = BitConverter.ToUInt16(PortResp.Reverse().ToArray(), 0)
                    Logger.Info($"Terracotta: server_port 返回 MC 端口 {McPortVal}")
                    Return McPortVal
                End Using
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "Scaffolding 查询 MC 端口失败")
            Return Nothing
        End Try
    End Function

    '发送一个 Scaffolding 协议请求并取回响应正文（status=0 时）。失败返回 Nothing。每次新建一条 TCP 连接。
    '帧格式：[种类长度 1B][namespace:path][body 长度 4B 大端][body]；响应：[status 1B][body 长度 4B 大端][body]。
    Private Function SendScaffoldingRequest(LocalPort As Integer, Ns As String, Path As String, Body As Byte()) As Byte()
        Try
            Using Client As New TcpClient()
                Client.SendTimeout = 5000
                Client.ReceiveTimeout = 5000
                Client.Connect("127.0.0.1", LocalPort)
                Using Stream = Client.GetStream()
                    Return SendScaffoldingRequest(Stream, Ns, Path, Body)
                End Using
            End Using
        Catch ex As Exception
            Logger.Warn(ex, $"Scaffolding 请求失败：{Ns}:{Path}")
            Return Nothing
        End Try
    End Function

    '在已有连接上发送一个 Scaffolding 请求（用于复用同一条 TCP 连接依次发送多个请求，匹配官方客户端行为）。
    Private Function SendScaffoldingRequest(Stream As NetworkStream, Ns As String, Path As String, Body As Byte()) As Byte()
        Dim Kind = Ns & ":" & Path
        Dim Req As New List(Of Byte) From {CByte(Kind.Length)}
        Req.AddRange(Text.Encoding.ASCII.GetBytes(Kind))
        Req.AddRange(BitConverter.GetBytes(CUInt(Body.Length)).Reverse().ToArray())
        Req.AddRange(Body)
        Stream.Write(Req.ToArray(), 0, Req.Count)
        Stream.Flush()
        '响应 [status 1B][body 长度 4B 大端][body]
        Dim Header(4) As Byte
        If Not ReadExact(Stream, Header) Then Return Nothing
        Dim BodyLen = BitConverter.ToUInt32(Header.Skip(1).Take(4).Reverse().ToArray(), 0)
        If Header(0) <> 0 Then
            Logger.Warn($"Terracotta: 请求 {Kind} 被房主拒绝（status={Header(0)}）")
            Return Nothing
        End If
        '关键修正：官方 player_ping 成功响应为「空 body」（PlayerPingRequest.ParseResponseBody: empty = success）。
        '原逻辑 BodyLen<1 直接 Return Nothing，会把成功误判为失败；长连接心跳依赖此返回值判断连接存活，
        '误判会导致每次心跳后错误地关闭长连接。空 body 应返回长度 0 的非 Nothing 数组表示成功。
        If BodyLen > 65535 Then Return Nothing
        Dim RespBody As Byte()
        If BodyLen = 0 Then
            RespBody = New Byte() {}
        Else
            ReDim RespBody(CInt(BodyLen) - 1)
            If Not ReadExact(Stream, RespBody) Then Return Nothing
        End If
        Return RespBody
    End Function

    '构造标准 Scaffolding 协议 player_ping 请求体 JSON（snake_case，与 PCL CE / HMCL 完全一致：仅 name / machine_id / vendor）。
    '官方 PlayerPingRequest 不含 scaffolding_version 字段，多余字段虽被 System.Text.Json 忽略，但为严格一致此处去掉。
    '大厅显示名：取设置页"用户名"，为空则回退默认值。房主加" 房主"后缀以便区分。
    Private ReadOnly Property LobbyPlayerName As String
        Get
            Dim U = Settings.Get(Of String)("LinkUsername")
            Return If(String.IsNullOrWhiteSpace(U), "PCL2", U)
        End Get
    End Property

    Private Function PlayerPingJson() As String
        Return "{""machine_id"":""" & GuestMachineId & """,""name"":""" & EscapeJson(LobbyPlayerName) & """,""vendor"":""" & EscapeJson(LobbyVendor) & """}"
    End Function

    '向房主发现端口发送 player_ping 心跳，把自己注册进房主成员列表（Terracotta 协议要求；不发则房主只显示自己）。
    '【对齐官方 ScaffoldingClient 的长连接模型】官方在 ConnectAsync 时建立单条 TCP 长连接并立即发一次 player_ping，
    '之后每 5 秒在同一条连接上发 player_ping + player_profiles_list，连接一直保持不断开。
    '此前 PCL2 每 4 秒新建短连接、发完即断，导致 HMCL/PCL CE 房主按连接生命周期移除本机（"没有pcl"），
    '且频繁建连/断连造成房主端状态抖动、连累其他访客加入报错。现改为复用长连接 + 断开自动重连。
    Private Sub SendTerracottaPlayerPing(LocalPort As Integer)
        If LocalPort <= 0 Then Return
        Dim Body = Text.Encoding.UTF8.GetBytes(PlayerPingJson())
        Try
            '若连接不存在或已断开，重建长连接（对齐官方 ConnectAsync：连接后立即 player_ping 握手注册）
            If GuestHeartClient Is Nothing OrElse GuestHeartStream Is Nothing OrElse Not GuestHeartClient.Connected Then
                CloseGuestHeartConnection()
                GuestHeartClient = New TcpClient()
                GuestHeartClient.SendTimeout = 15000
                '对齐 QueryTerracottaMcPort：Terracotta 中继延迟实测可达 1000ms，5 秒读超时会误判失败，提到 30 秒
                GuestHeartClient.ReceiveTimeout = 30000
                GuestHeartClient.Connect("127.0.0.1", LocalPort)
                GuestHeartStream = GuestHeartClient.GetStream()
                Dim Reg = SendScaffoldingRequest(GuestHeartStream, "c", "player_ping", Body)
                If Reg Is Nothing Then
                    Logger.Warn("Terracotta: 长连接 player_ping 注册无响应（成员列表可能不显示本机）")
                Else
                    Logger.Info("Terracotta: 长连接 player_ping 注册成功，成员列表已显示本机")
                    '【11-21 关键补救】短连接查询 server_port 失败时 MC 被错误转发到 Scaffolding 端口/默认端口，
                    '导致游戏内"连接中断"。长连接注册稳定后，在同一条连接上补查 server_port；
                    '若拿到真实 MC 端口，删除旧 MC 转发并按正确端口重建。
                    If Not GuestMcPortConfirmed Then RetryMcPortViaLongConnection()
                End If
            Else
                '复用长连接续期：只发 player_ping 保活。
                '【11-21 修正】此前续期还会再发一个 player_profiles_list 并等响应；在实测 Ping≈1000ms 的恶劣网络下，
                '两次请求串行等待会让单轮心跳耗时数秒，逼近房主侧 10 秒成员超时，可能被误判离线而移除本机（"没有名字"）。
                'player_ping 本身就是官方保活请求，移除多余的列表请求，并加 DEBUG 日志便于确认心跳确实在持续。
                Dim Resp = SendScaffoldingRequest(GuestHeartStream, "c", "player_ping", Body)
                If Resp Is Nothing Then
                    Logger.Warn("Terracotta: player_ping 心跳无响应，将重连")
                    CloseGuestHeartConnection()
                Else
                    Logger.Info("Terracotta: player_ping 心跳续期成功（保活）")
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "Scaffolding 长连接 player_ping 失败，将重连")
            CloseGuestHeartConnection()
        End Try
    End Sub

    '用已建立的长连接补查 server_port，拿到真实 MC 端口后重建访客 MC 端口转发。
    '仅在短连接查询失败（MC 端口回退到发现端口或 25565）时调用，对齐官方"同一条连接上握手+查端口"模型。
    Private Sub RetryMcPortViaLongConnection()
        If GuestHeartStream Is Nothing Then Return
        Try
            Dim PortResp = SendScaffoldingRequest(GuestHeartStream, "c", "server_port", New Byte() {})
            If PortResp Is Nothing OrElse PortResp.Length <> 2 Then
                Logger.Warn("Terracotta: 长连接补查 server_port 仍失败，维持原 MC 端口")
                Return
            End If
            Dim RealMcPort = CInt(BitConverter.ToUInt16(PortResp.Reverse().ToArray(), 0))
            If RealMcPort < 1 OrElse RealMcPort > 65535 Then Return
            If RealMcPort = ServerPort Then
                GuestMcPortConfirmed = True
                Return
            End If
            Logger.Info($"Terracotta: 长连接补查 server_port 成功，真实 MC 端口 {RealMcPort}（原错误值 {ServerPort}），重建 MC 转发")
            ServerPort = RealMcPort
            '先删掉旧的 4 条 MC 转发（指向错误端口），再按正确端口重建
            Dim Cli = $"-p 127.0.0.1:{GuestRpcPort} "
            For Each Proto In {"tcp", "udp"}
                For Each Bind In {"127.0.0.1", "[::]"}
                    RunEasyTierCli(Cli & $"port-forward remove {Proto} {Bind}:{GuestClientPort}")
                Next
            Next
            RunEasyTierCli(Cli & $"port-forward add tcp 127.0.0.1:{GuestClientPort} {GuestHostIp}:{ServerPort}")
            RunEasyTierCli(Cli & $"port-forward add udp 127.0.0.1:{GuestClientPort} {GuestHostIp}:{ServerPort}")
            RunEasyTierCli(Cli & $"port-forward add tcp [::]:{GuestClientPort} {GuestHostIp}:{ServerPort}")
            RunEasyTierCli(Cli & $"port-forward add udp [::]:{GuestClientPort} {GuestHostIp}:{ServerPort}")
            GuestMcPortConfirmed = True
            Logger.Info($"已重建 MC 转发 localhost:{GuestClientPort} → {GuestHostIp}:{ServerPort}")
        Catch ex As Exception
            Logger.Warn(ex, "Terracotta: 长连接补查 server_port/重建转发异常")
        End Try
    End Sub

    '关闭访客心跳长连接（断开/退出/重连时调用）
    Private Sub CloseGuestHeartConnection()
        If GuestHeartStream IsNot Nothing Then
            Try : GuestHeartStream.Dispose() : Catch : End Try
            GuestHeartStream = Nothing
        End If
        If GuestHeartClient IsNot Nothing Then
            Try : GuestHeartClient.Close() : Catch : End Try
            GuestHeartClient = Nothing
        End If
    End Sub

    '访客心跳回调：周期性向房主发送 player_ping，使其成员列表显示本机；进程退出或离开房间时停止。
    Private Sub GuestPingCallback(State As Object)
        If GuestPingTimer Is Nothing OrElse Not GuestHeartbeatActive Then Return
        If ProcessCore Is Nothing OrElse ProcessCore.HasExited Then
            StopGuestHeartbeat()
            Return
        End If
        Try
            SendTerracottaPlayerPing(GuestScaffoldPort)
        Catch ex As Exception
            Logger.Warn(ex, "Scaffolding 心跳发送失败")
        End Try
    End Sub

    '启动访客心跳：立即注册一次，之后每 3 秒续期。
    '官方为 5 秒、房主侧 10 秒无心跳即移除成员；实测 Terracotta 中继 Ping 可达 1000ms，
    '5 秒间隔叠加网络抖动/单轮请求耗时容易逼近 10 秒超时导致被移除。改为 3 秒留足 3 倍余量。
    Private Sub StartGuestHeartbeat(LocalPort As Integer)
        GuestScaffoldPort = LocalPort
        GuestHeartbeatActive = True
        SendTerracottaPlayerPing(LocalPort)
        If GuestPingTimer Is Nothing Then GuestPingTimer = New Threading.Timer(AddressOf GuestPingCallback, Nothing, 3000, 3000)
    End Sub

    '停止访客心跳并释放定时器与长连接。
    Private Sub StopGuestHeartbeat()
        GuestHeartbeatActive = False
        If GuestPingTimer IsNot Nothing Then
            Try : GuestPingTimer.Dispose() : Catch : End Try
            GuestPingTimer = Nothing
        End If
        CloseGuestHeartConnection()
    End Sub
    '从网络流中精确读取指定长度字节，网络分包时循环读取；不足则返回 False
    Private Function ReadExact(Stream As NetworkStream, Buffer As Byte()) As Boolean
        Dim Offset As Integer = 0
        While Offset < Buffer.Length
            Dim ReadCount = Stream.Read(Buffer, Offset, Buffer.Length - Offset)
            If ReadCount <= 0 Then Return False
            Offset += ReadCount
        End While
        Return True
    End Function

    Private Class Peer
        ''' <summary>
        ''' 该节点的类型。
        ''' </summary>
        Public ReadOnly Type As Types
        Public Enum Types
            ''' <summary>
            ''' 客户端。
            ''' </summary>
            Client
            ''' <summary>
            ''' 服务器。
            ''' </summary>
            Server
            ''' <summary>
            ''' 公共节点。
            ''' </summary>
            Misc
            ''' <summary>
            ''' 自己，或者自己的重复（它可能返回多个自己）。
            ''' </summary>
            Self
        End Enum
        ''' <summary>
        ''' 与该节点的延迟 (ms)。
        ''' 若是自己则为 0。
        ''' </summary>
        Public ReadOnly Ping As Double
        ''' <summary>
        ''' 名称。
        ''' </summary>
        Public ReadOnly Name As String
        ''' <summary>
        ''' 是否通过中继连接。
        ''' </summary>
        Public ReadOnly Relay As Boolean
        ''' <summary>
        ''' NAT 类型。
        ''' </summary>
        Public ReadOnly NATType As NATTypes

        ''' <summary>
        ''' 该节点在 EasyTier 虚拟网络内的 IPv4 地址（CLI peer 的 ipv4 字段）。
        ''' 访客必须用【房主实际的 ipv4】做端口转发目标，不能硬编码 10.114.51.41——
        ''' 官方 PCL CE 即取 hostInfo.Ip = info.Ipv4。
        ''' </summary>
        Public ReadOnly Ipv4 As String

        ''' <summary>
        ''' 从 CLI 给出的信息分析对应的数据。
        ''' </summary>
        Public Sub New(Info As JObject)
            '类别
            Dim PeerName = Info("hostname").ToString
            If Info("cost").ToString = "Local" Then
                Type = Types.Self
            ElseIf PeerName.StartsWithF("scaffolding-mc-server-") Then
                'Terracotta / 陶瓦联机：房主 hostname 固定为 scaffolding-mc-server-{发现端口}，
                '与是否启用 TUN 无关（--no-tun 下虚拟 IP 10.114.51.41 不一定会出现在 ipv4 字段），
                '故以 hostname 前缀作为房主判定的唯一依据（官方 PCL CE / HMCL 同此逻辑）
                Type = Types.Server
            ElseIf PeerName.StartsWithF("Client") Then
                Type = Types.Client
            Else
                Type = Types.Misc
            End If
            '基础信息
            Double.TryParse(Info("lat_ms"), NumberStyles.Any, CultureInfo.InvariantCulture, Ping)
            Name = PeerName
            Relay = Info("cost").ToString.ContainsIgnoreCase("relay")
            NATType = EnumUtils.FromString(Of NATTypes)(Info("nat_type"))
            '虚拟网 IPv4（官方据此做端口转发目标）；字段可能缺失，用空串表示
            Ipv4 = If(Info("ipv4") Is Nothing, "", Info("ipv4").ToString)
        End Sub
        Public Overrides Function ToString() As String
            Return $"{Type} - {Name} - Ping {Ping:0.0}ms [中继? {Relay}] - NAT {NATType}"
        End Function
    End Class
    Private Enum NATTypes
        'https://github.com/EasyTier/EasyTier/blob/6bb2fd9a15ab2499bdeabdcc3a925e9bd9aebf50/easytier/src/proto/common.proto#L129
        Unknown = 0
        OpenInternet = 1
        NoPAT = 2
        FullCone = 3
        Restricted = 4
        PortRestricted = 5
        Symmetric = 6
        SymUdpFirewall = 7
        SymmetricEasyInc = 8
        SymmetricEasyDec = 9
        ''' <summary>
        ''' 尚未获取。
        ''' </summary>
        Pending = 10
    End Enum

    ''' <summary>
    ''' 当前的节点列表，使用 RefreshPeerLoader 来刷新。
    ''' 若尚未成功获取过则为 Nothing，但保证在加载完成后至少是一个列表。
    ''' </summary>
    Private Peers As List(Of Peer) = Nothing

    '【PCL TB】联机好友列表：对外暴露当前已连接成员（供 PageLinkFriends 使用）
    Public Class OnlineMember
        Public Property Name As String = ""
        Public Property Ip As String = ""
        Public Property Ping As Double = 0
        Public Property Relayed As Boolean = False
        Public Property IsHost As Boolean = False
        Public Property Nat As String = ""
    End Class

    Public Function GetOnlineMembers() As List(Of OnlineMember)
        Dim Result As New List(Of OnlineMember)
        If Peers Is Nothing Then Return Result
        For Each P In Peers
            '【PCL TB】只按名称特征过滤公共中继节点，不能按 Type/IPv4 过滤：
            ' - CE/HMCL 玩家的 hostname 是 "PECMD"、"PCL2 房主" 等，会被判为 Types.Misc；
            ' - --no-tun 模式下真实玩家的 ipv4 字段也可能为空。
            '所以只有明确的中继服务器名称才排除。
            Dim N = If(P.Name, "").ToLowerInvariant()
            If N.StartsWith("publicserver") OrElse N.StartsWith("public.easytier") OrElse
               N.StartsWith("public2.easytier") OrElse N.StartsWith("etnode") OrElse
               N.Contains("relay") OrElse N.Contains("中继") Then Continue For
            Result.Add(New OnlineMember With {
                .Name = P.Name,
                .Ip = P.Ipv4,
                .Ping = P.Ping,
                .Relayed = P.Relay,
                .IsHost = (P.Type = Peer.Types.Server),
                .Nat = P.NATType.ToString()
            })
        Next
        Return Result.OrderByDescending(Function(m) m.IsHost).ThenBy(Function(m) m.Ping).ToList()
    End Function

    Public Shared ReadOnly Property IsLinkConnected As Boolean
        Get
            Return LinkState = LinkStates.Finished
        End Get
    End Property
    ''' <summary>
    ''' 自己的 NAT 类型。
    ''' </summary>
    Private NATType As NATTypes = NATTypes.Pending

    ''' <summary>
    ''' 调用 EasyTier CLI 获取已连接节点信息。
    ''' 这会过滤掉尚未完成连接的其他节点以及自己。
    ''' 若在加载完成后连续获取失败 3 次，则会强制断开连接。
    ''' </summary>
    Private RefreshPeerLoader As New LoaderTask(Of Integer, List(Of Peer))("EasyTier CLI", AddressOf RefreshPeer)
    Private Sub RefreshPeer()
        Try
            Dim CliResult = RunEasyTierCli($"-o json -p 127.0.0.1:{RPCPort} peer")
            '解析
            If Not CliResult.Contains("lat_ms") Then Throw New Exception("CLI 调用失败：" & vbCrLf & CliResult)
            If GetUuid() Mod If(ModeDebug, 23, 103) = 0 Then Logger.Info($"CLI 输出抽样：{vbCrLf}{CliResult}")
            Dim NewPeers As New List(Of Peer)
            For Each Line As JObject In CType(CliResult.DeserializeJson(), JArray)
                Try
                    Dim Peer = New Peer(Line)
                    If Peer.Type = Peer.Types.Self Then
                        NATType = Peer.NATType '记录自己的 NAT
                    Else
                        NewPeers.Add(Peer)
                    End If
                Catch exx As Exception
                    Logger.Warn(exx, $"错误的信息（{Line}）")
                End Try
            Next
            '完成
            Peers = NewPeers
            FailCount = 0
        Catch ex As Exception
            Logger.Warn(ex, "获取节点信息失败")
            If LinkState = LinkStates.Finished Then
                FailCount += 1
                If FailCount >= 4 Then Panic("获取节点信息失败", ex.Message)
            End If
        End Try
    End Sub
    ''' <summary>
    ''' CLI 调用连续失败的次数。
    ''' </summary>
    Private FailCount As Integer = 0

    ''' <summary>
    ''' 根据当前的节点列表获取 Ping 值。
    ''' 服务端会返回所有节点中最低的 Ping，客户端会返回服务端的 Ping。
    ''' 0 代表尚不可用。
    ''' </summary>
    Private Function GetPeerPing() As Double
        Dim Peer = GetTargetPeer()
        If Peer Is Nothing Then Return 0
        Return Peer.Ping
    End Function
    ''' <summary>
    ''' 服务端会返回所有节点中 Ping 大于 0 最低的那一个，客户端会返回服务端。
    ''' 若没有则为 Nothing。
    ''' </summary>
    Private Function GetTargetPeer() As Peer
        If Peers Is Nothing Then Return Nothing
        Dim Targets As IEnumerable(Of Peer)
        If IsServerSide Then
            Targets = Peers.Where(Function(p) p.Ping > 0)
        Else
            Targets = Peers.Where(Function(p) p.Type = Peer.Types.Server AndAlso p.Ping > 0)
        End If
        If Not Targets.Any Then Return Nothing
        '返回 Ping 且最低的那个
        Dim MinPing = Targets.Min(Function(p) p.Ping)
        Return Targets.First(Function(p) p.Ping = MinPing)
    End Function

    ''' <summary>
    ''' 获取当前房间中的人数，包括自己。
    ''' 0 代表不可用。
    ''' </summary>
    Private ReadOnly Property PeopleCount As Integer
        Get
            If IsServerSide Then
                '房主：用 Scaffolding 成员列表（访客发 player_ping 注册）作为权威人数来源。
                '此前按 EasyTier peer 类型统计，但 PCL CE / HMCL 访客的 hostname 是 GUID（非 Client 前缀），
                '被判成 Types.Misc 而排除，导致房主永远显示"1人"（实际访客已在成员列表）。
                '官方房主侧成员 10 秒无心跳即移除，这里同样过滤 10 秒未续期的成员。
                Dim AliveCount As Integer = 0
                SyncLock ScaffoldMembersLock
                    '用 Where(...).Count()：VB 中 .Values.Count 是属性，会遮蔽 Linq 的 Count(predicate) 扩展方法（BC32016）
                    AliveCount = ScaffoldMembers.Values.Where(Function(m) (Date.Now - m.LastSeen).TotalSeconds <= 10).Count()
                End SyncLock
                Return AliveCount + 1 '加上房主自己
            End If
            '访客：仍按 EasyTier peer 统计（访客侧没有 Scaffolding 服务端成员表）
            If Peers Is Nothing Then Return 0
            Return Peers.Where(Function(p) p.Type <> Peer.Types.Misc).Count() + 1 '加上自己
        End Get
    End Property

#End Region

#Region "定时任务"

    '启动
    Private Sub StartTimerThread() Handles Me.Loaded
        Static IsTimerStarted As Boolean = False
        If IsTimerStarted Then Return
        RunInNewThread(
        Sub()
            Dim Counter As Integer = 0
            Do While True
                Try
                    Thread.Sleep(200)
                    Counter += 200
                    '每秒执行一次
                    If Counter >= 1000 Then
                        Counter = 0
                        Update()
                    End If
                    '每 200ms 更新进度条
                    If LinkState = LinkStates.Loading Then RunInUi(AddressOf UpdateProgressBar)
                Catch ex As Exception
                    Logger.Error(ex, "联机模块主时钟出错")
                    Thread.Sleep(10000)
                End Try
            Loop
        End Sub, "Link Timer")
    End Sub

    '每秒或进入页面时触发
    Private Sub Update() Handles Me.Loaded
        If LinkState <> LinkStates.Finished Then Return
        '重新获取信息
        SyncLock RefreshPeerLoader.LockState
            If RefreshPeerLoader.State <> LoadState.Loading Then RefreshPeerLoader.Start(IsForceRestart:=True)
        End SyncLock
        '更新 UI
        If FrmMain.PageCurrent = FormMain.PageType.Link Then
            RunInUi(
            Sub()
                'Logo 旋转动画
                AniStart(AaRotateTransform(ImgFinishLogo, 500, 5000), "Link Logo Rotation")
                'Ping
                Dim Ping As Double = GetPeerPing()
                Dim Connecting As Boolean = Ping Mod 500 = 0 OrElse $"{Ping:0.0}" = "1.0" OrElse FailCount > 0
                If Connecting Then
                    LabFinishPing.Text = "连接优化中"
                Else
                    LabFinishPing.Text = If(Ping >= 10, $"{Ping:0} ms", $"{Ping:0.0} ms")
                End If
                '人数显示
                LabFinishPlayer.Text = PeopleCount & "  人"
                '------------------------
                '  提示条
                '------------------------
                HintFinish.Visibility = Visibility.Collapsed
                If IsServerSide Then Return '服务端没有需要显示的提示
                If Connecting Then Return '连接稳定过程中不显示提示
                '中继提示
                Dim Server As Peer = GetTargetPeer()
                If Server Is Nothing Then Return
                If Server.Relay Then
                    If NATType >= NATTypes.Symmetric AndAlso Server.NATType >= NATTypes.Symmetric Then
                        HintFinish.Text = "你和房主的网络环境都不太好，"
                    ElseIf NATType >= NATTypes.Symmetric Then
                        HintFinish.Text = "你的网络环境不太好，"
                    ElseIf Server.NATType >= NATTypes.Symmetric Then
                        HintFinish.Text = "房主的网络环境不太好，"
                    Else
                        HintFinish.Text = "你或者房主的网络环境不太好，"
                    End If
                    If String.IsNullOrWhiteSpace(Settings.Get(Of String)("LinkCustomPeer")) Then
                        HintFinish.Text &= "正使用社区节点进行中继。"
                    Else
                        HintFinish.Text &= "正通过自定义节点进行中继。"
                    End If
                    HintFinish.Visibility = Visibility.Visible
                    HintFinish.Theme = MyHint.Themes.Yellow
                    Return
                End If
                '环境比房主更好的提示
                If NATType >= NATTypes.PortRestricted Then Return '自身的 NAT 为 2 或更好
                If Server.NATType < NATTypes.PortRestricted Then Return '房主的 NAT 为 3 或更差
                Dim OtherPlayers = Peers.Where(Function(p) p.Type = Peer.Types.Client).ToList()
                If Not OtherPlayers.Any() Then Return '房间里还有其他玩家
                If OtherPlayers.Any(Function(p) p.Relay) Then Return '自己可以与所有玩家打洞
                If OtherPlayers.All(Function(p) p.NATType < NATTypes.PortRestricted) Then Return '任意其他玩家的 NAT 为 3 或更差
                HintFinish.Visibility = Visibility.Visible
                HintFinish.Theme = MyHint.Themes.Blue
                HintFinish.Text = "你的网络环境比房主更好！如果你来当房主，其他玩家或许能更加流畅！"
            End Sub)
        End If
        '检查核心状态
        CheckCrash()
        '检查节点状态
        If Not Peers.Any Then
            Panic("网络连接已断开", "请检查你的网络环境是否正常。")
            Return
        End If
        If Not IsServerSide AndAlso Not Peers.Any(Function(p) p.Type = Peer.Types.Server) Then
            MyMsgBox("房主已离开房间！", "联机结束")
            ChangeState(LinkStates.Waiting)
            Return
        End If
        '广播联机房间端口
        If Not IsServerSide Then
            Try
                Static BroadcastSocket As New Socket(SocketType.Dgram, ProtocolType.Udp)
                BroadcastSocket.SendTo(
                    Encoding.UTF8.GetBytes($"[MOTD]PCL 联机房间[/MOTD][AD]{ClientPort}[/AD]"),
                    SocketFlags.None,
                    New IPEndPoint(IPAddress.Loopback, 4445))
            Catch ex As Exception
                Logger.Warn(ex, "广播联机房间端口失败")
            End Try
        End If
    End Sub
    ''' <summary>
    ''' 检查联机模块是否崩溃。
    ''' </summary>
    Private Sub CheckCrash()
        If ProcessCore IsNot Nothing AndAlso Not ProcessCore.HasExited Then Return
        Panic("联机模块已崩溃", "近期日志：" & vbCrLf & LogHistory.Join(vbCrLf))
    End Sub

    '==================== 房主侧 Scaffolding 服务端（Terracotta / 陶瓦联机） ====================
    '让 HMCL / PCL CE 等标准 Terracotta 访客能加入本 PCL2 房间：响应 ping（回显指纹）、
    'server_port（回真实 MC 端口）、player_ping（登记成员）、player_profiles_list（返回成员列表）、protocols（协商）。

    Private Class ScaffoldMember
        Public MachineId As String
        Public Name As String
        Public Vendor As String
        Public LastSeen As Date
    End Class

    Private Class ScaffoldFrame
        Public Ns As String
        Public Path As String
        Public Body As Byte()
    End Class

    '启动房主侧 Scaffolding 服务端。严格对齐官方：仅监听 127.0.0.1:发现端口（回环）。
    '访客通过 EasyTier 端口转发把「指向房主虚拟 IP 10.114.51.41:发现端口」的流量路由到本机回环监听，
    '从而被 Scaffolding 服务端命中。回环监听避免把服务端直接暴露到公网，与 PCL CE / HMCL 一致。
    Private Sub StartScaffoldServer(DiscoveryPort As Integer, McPort As Integer)
        ScaffoldServerMcPort = McPort
        ScaffoldServerActive = True
        If DiscoveryPort > 0 Then
            Try
                Dim L1 As System.Net.Sockets.TcpListener = New System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, DiscoveryPort)
                L1.Server.SetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.ReuseAddress, True)
                L1.Start(128)
                ScaffoldServerListeners.Add(L1)
                Dim L1c As System.Net.Sockets.TcpListener = L1
                Dim T1 As New System.Threading.Thread(Sub() ScaffoldAcceptLoop(L1c))
                T1.IsBackground = True
                T1.Name = "TerracottaScaffoldServer"
                T1.Start()
                ScaffoldServerThreads.Add(T1)
                Logger.Info($"Terracotta: 房主 Scaffolding 服务端已启动，监听 127.0.0.1:{DiscoveryPort}（真实 MC 端口 {McPort}）")
            Catch ex As Exception
                Logger.Warn(ex, $"Terracotta: Scaffolding 监听失败（端口 {DiscoveryPort}，可能被占用）")
            End Try
        End If
    End Sub

    Private Sub ScaffoldAcceptLoop(Listener As System.Net.Sockets.TcpListener)
        While ScaffoldServerActive AndAlso Listener IsNot Nothing
            Dim Client As System.Net.Sockets.TcpClient
            Try
                Client = Listener.AcceptTcpClient()
            Catch ex As Exception
                If ScaffoldServerActive Then Logger.Warn(ex, "Terracotta: 接受 Scaffolding 连接出错")
                Exit While
            End Try
            Try
                Client.SendTimeout = 15000
                '关键：HMCL / PCL CE 的 Scaffolding 客户端心跳间隔正好是 5 秒，且 player_profiles_list
                '只在心跳时（第 5 秒）拉取。若此处 ReceiveTimeout=5000，网络稍有延迟就会在心跳到达前
                '先超时，服务端主动断开 → 客户端判定房主掉线（连一会就断）且永远拉不到成员列表（没房主名字）。
                '官方 ScaffoldingServer 用长连接 + CancellationToken，不设读超时。这里设 30 秒作为兜底清理，
                '远大于 5 秒心跳，既不误断，又不会让异常连接永久挂住线程。
                Client.ReceiveTimeout = 30000
            Catch
            End Try
            Dim C As System.Net.Sockets.TcpClient = Client
            Dim T As New System.Threading.Thread(Sub() HandleScaffoldClient(C))
            T.IsBackground = True
            T.Start()
        End While
    End Sub

    '处理单个 Scaffolding 客户端连接：标准客户端会在同一条连接上依次发 ping / player_ping / protocols / server_port 等。
    Private Sub HandleScaffoldClient(Client As System.Net.Sockets.TcpClient)
        Try
            Using Client
                Dim Stream = Client.GetStream()
                Do
                    Dim Frame = ReadScaffoldFrame(Stream)
                    If Frame Is Nothing Then Exit Do
                    Select Case Frame.Path
                        Case "ping"
                            '回显 16 字节指纹（房主原样回用于校验）
                            WriteScaffoldResponse(Stream, 0, If(Frame.Body, New Byte() {}))
                        Case "server_port"
                            '回 2 字节大端的真实 MC 端口
                            Dim B(1) As Byte
                            B(0) = CByte((ScaffoldServerMcPort >> 8) And &HFF)
                            B(1) = CByte(ScaffoldServerMcPort And &HFF)
                            WriteScaffoldResponse(Stream, 0, B)
                        Case "player_ping"
                            RegisterScaffoldMember(Frame.Body)
                            WriteScaffoldResponse(Stream, 0, New Byte() {})
                        Case "player_profiles_list"
                            WriteScaffoldResponse(Stream, 0, Text.Encoding.UTF8.GetBytes(BuildPlayerProfiles()))
                        Case "protocols"
                            '官方 GetProtocolsHandler：以 \0 分隔的字符串，且每个协议含 c: 命名空间前缀
                            Dim Pb = Text.Encoding.ASCII.GetBytes("c:ping" & vbNullChar & "c:protocols" & vbNullChar & "c:server_port" & vbNullChar & "c:player_ping" & vbNullChar & "c:player_profiles_list")
                            WriteScaffoldResponse(Stream, 0, Pb)
                        Case Else
                            WriteScaffoldResponse(Stream, 0, New Byte() {})
                    End Select
                Loop
            End Using
        Catch ex As Exception
            '连接断开，正常忽略
        End Try
    End Sub

    '读取一个 Scaffolding 请求帧 [种类长度 1B][namespace:path][body 长度 4B 大端][body]；连接关闭或无数据返回 Nothing。
    Private Function ReadScaffoldFrame(Stream As System.Net.Sockets.NetworkStream) As ScaffoldFrame
        Try
            Dim LenBuf(0) As Byte
            If Not ReadExact(Stream, LenBuf) Then Return Nothing
            Dim KindLen = LenBuf(0)
            If KindLen <= 0 OrElse KindLen > 200 Then Return Nothing
            Dim NpBuf(KindLen - 1) As Byte
            If Not ReadExact(Stream, NpBuf) Then Return Nothing
            Dim Np = Text.Encoding.UTF8.GetString(NpBuf)
            Dim Colon = Np.IndexOf(":"c)
            Dim Ns = If(Colon >= 0, Np.Substring(0, Colon), Np)
            Dim Path = If(Colon >= 0, Np.Substring(Colon + 1), "")
            Dim BLBuf(3) As Byte
            If Not ReadExact(Stream, BLBuf) Then Return Nothing
            Dim BodyLen = (CInt(BLBuf(0)) << 24) Or (CInt(BLBuf(1)) << 16) Or (CInt(BLBuf(2)) << 8) Or CInt(BLBuf(3))
            If BodyLen < 0 OrElse BodyLen > 65535 Then Return Nothing
            Dim Body(BodyLen - 1) As Byte
            If BodyLen > 0 AndAlso Not ReadExact(Stream, Body) Then Return Nothing
            Dim F As New ScaffoldFrame()
            F.Ns = Ns : F.Path = Path : F.Body = Body
            Return F
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    '写一个 Scaffolding 响应帧：[status 1B][body 长度 4B 大端][body]。
    Private Sub WriteScaffoldResponse(Stream As System.Net.Sockets.NetworkStream, Status As Byte, Body As Byte())
        Dim Header(4) As Byte
        Header(0) = Status
        Header(1) = CByte((Body.Length >> 24) And &HFF)
        Header(2) = CByte((Body.Length >> 16) And &HFF)
        Header(3) = CByte((Body.Length >> 8) And &HFF)
        Header(4) = CByte(Body.Length And &HFF)
        Stream.Write(Header, 0, 5)
        If Body.Length > 0 Then Stream.Write(Body, 0, Body.Length)
        Stream.Flush()
    End Sub

    '解析 player_ping 的 JSON 并登记成员（官方字段：machine_id / name / vendor，snake_case）。
    Private Sub RegisterScaffoldMember(Body As Byte())
        If Body Is Nothing OrElse Body.Length = 0 Then Return
        Try
            Dim Json = Text.Encoding.UTF8.GetString(Body)
            Dim Mid = JsonField(Json, "machine_id")
            Dim Name = JsonField(Json, "name")
            Dim Vendor = JsonField(Json, "vendor")
            If String.IsNullOrEmpty(Mid) Then Return
            SyncLock ScaffoldMembersLock
                ScaffoldMembers(Mid) = New ScaffoldMember With {.MachineId = Mid, .Name = Name, .Vendor = Vendor, .LastSeen = Date.Now}
            End SyncLock
            Logger.Info($"Terracotta: 房主收到成员注册 {Name}（{Vendor}），当前已注册 {ScaffoldMembers.Count} 人")
        Catch ex As Exception
            Logger.Warn(ex, "Terracotta: 解析 player_ping 失败")
        End Try
    End Sub

    '从简单 JSON 中提取字符串字段值（支持 \ 转义）。用于 player_ping 解析，避免引入外部 JSON 依赖。
    Private Function JsonField(Json As String, Key As String) As String
        Dim i = Json.IndexOf("""" & Key & """")
        If i < 0 Then Return ""
        Dim j = Json.IndexOf(":", i)
        If j < 0 Then Return ""
        Dim k = j + 1
        While k < Json.Length AndAlso (Json(k) = " "c OrElse Json(k) = vbTab OrElse Json(k) = vbCr OrElse Json(k) = vbLf)
            k += 1
        End While
        If k >= Json.Length OrElse Json(k) <> """"c Then Return ""
        k += 1
        Dim Sb As New Text.StringBuilder()
        While k < Json.Length AndAlso Json(k) <> """"c
            If Json(k) = "\"c AndAlso k + 1 < Json.Length Then
                k += 1
                '【PCL TB】解码 \uXXXX，否则跨启动器中文名会变成 u4E2D 之类的乱码
                If Json(k) = "u"c AndAlso k + 4 < Json.Length Then
                    Dim Hex As String = Json.Substring(k + 1, 4)
                    Dim Code As Integer = 0
                    If Integer.TryParse(Hex, Globalization.NumberStyles.HexNumber, Globalization.CultureInfo.InvariantCulture, Code) Then
                        Sb.Append(ChrW(Code))
                        k += 5
                        Continue While
                    End If
                End If
                '常见转义：\ 和 " 保留原字符
                Select Case Json(k)
                    Case "n"c : Sb.Append(vbLf)
                    Case "r"c : Sb.Append(vbCr)
                    Case "t"c : Sb.Append(vbTab)
                    Case Else : Sb.Append(Json(k))
                End Select
                k += 1
                Continue While
            End If
            Sb.Append(Json(k))
            k += 1
        End While
        Return Sb.ToString()
    End Function

    '构造 player_profiles_list 响应（严格对齐 PCL CE / HMCL：snake_case，含 kind 字段 HOST/GUEST，无 is_host / scaffolding_version）。
    '房主自身以 machine_id=本机实例 ID、kind=HOST 出现在列表首位，其余成员 kind=GUEST。
    Private Function BuildPlayerProfiles() As String
        Dim Items As New List(Of String)()
        Items.Add($"{{""machine_id"":""{EscapeJson(GuestMachineId)}"",""name"":""{EscapeJson(LobbyPlayerName)} 房主"",""vendor"":""{EscapeJson(LobbyVendor)}"",""kind"":""HOST""}}")
        SyncLock ScaffoldMembersLock
            For Each M In ScaffoldMembers.Values
                Items.Add($"{{""machine_id"":""{EscapeJson(M.MachineId)}"",""name"":""{EscapeJson(M.Name)}"",""vendor"":""{EscapeJson(M.Vendor)}"",""kind"":""GUEST""}}")
            Next
        End SyncLock
        Return "[" & String.Join(",", Items) & "]"
    End Function

    Private Function EscapeJson(s As String) As String
        If s Is Nothing Then Return ""
        Return s.Replace("\", "\\").Replace("""", "\""").Replace(vbCrLf, "\n").Replace(vbLf, "\n").Replace(vbCr, "\n")
    End Function

    '停止房主侧 Scaffolding 服务端并清空成员列表。
    Private Sub StopScaffoldServer()
        ScaffoldServerActive = False
        For Each L As System.Net.Sockets.TcpListener In ScaffoldServerListeners
            Try
                L.Stop()
            Catch
            End Try
        Next
        For Each T As System.Threading.Thread In ScaffoldServerThreads
            Try
                T.Join(1000)
            Catch
            End Try
        Next
        ScaffoldServerListeners.Clear()
        ScaffoldServerThreads.Clear()
            SyncLock ScaffoldMembersLock
            ScaffoldMembers.Clear()
        End SyncLock
    End Sub

#End Region

End Class
