Imports System.Runtime.InteropServices

''' <summary>
''' 【PCL TB】Windows 窗口视觉特效模块。
''' 提供 Win11 系统圆角、亚克力 / Mica / 毛玻璃背景，并针对新版 Windows 的分屏（Snap）做兼容处理。
''' 所有 DWM 调用都做异常保护与返回值检查：系统不支持或调用失败时会静默降级，
''' 不影响 PCL 原有的自绘圆角、阴影与半透明观感。
''' </summary>
Module ModWindowBackdrop

    ''' <summary>窗口背景特效种类。</summary>
    Public Enum BackdropMode As Integer
        [Off] = 0
        ''' <summary>亚克力：背景模糊 + 轻微着色（兼容 Win10 1809+ 与 Win11）。</summary>
        Acrylic = 1
        ''' <summary>Mica：Win11 原生不透明材质，最贴近系统窗口。</summary>
        Mica = 2
        ''' <summary>毛玻璃：强模糊（兼容 Win10 1809+）。</summary>
        Blur = 3
    End Enum

#Region "Win32 结构"

    <StructLayout(LayoutKind.Sequential)>
    Private Structure AccentPolicy
        Public AccentState As Integer
        Public AccentFlags As Integer
        Public GradientColor As Integer
        Public AnimationId As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure WindowCompositionAttributeData
        Public Attribute As Integer
        Public Data As IntPtr
        Public Size As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
    Private Structure OSVersionInfoEx
        Public OsVersionInfoSize As Integer
        Public MajorVersion As Integer
        Public MinorVersion As Integer
        Public BuildNumber As Integer
        Public PlatformId As Integer
        <MarshalAs(UnmanagedType.ByValTStr, SizeConst:=128)>
        Public VersionString As String
        Public ServicePackMajor As Short
        Public ServicePackMinor As Short
        Public SuiteMask As Short
        Public ProductType As Byte
        Public Reserved As Byte
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure PointApi
        Public X As Integer
        Public Y As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure MinMaxInfo
        Public Reserved As PointApi
        Public MaxSize As PointApi
        Public MaxPosition As PointApi
        Public MinTrackSize As PointApi
        Public MaxTrackSize As PointApi
    End Structure

#End Region

#Region "常量"

    Private Const WCA_ACCENT_POLICY As Integer = 19
    Private Const ACCENT_DISABLED As Integer = 0
    Private Const ACCENT_ENABLE_BLURBEHIND As Integer = 3
    Private Const ACCENT_ENABLE_ACRYLICBLURBEHIND As Integer = 4

    Private Const DWMWA_WINDOW_CORNER_PREFERENCE As Integer = 33
    Private Const DWMWA_SYSTEMBACKDROP_TYPE As Integer = 38
    Private Const DWMWCP_ROUND As Integer = 2
    Private Const DWMSBT_MAINWINDOW As Integer = 2       ' Mica
    Private Const DWMSBT_TRANSIENTWINDOW As Integer = 3  ' Acrylic（临时窗口）

    '亚克力 / 毛玻璃的着色，ABGR 格式：低透明度白，保证 PCL 原有内容不被冲淡
    Private Const AcrylicTint As Integer = &H30FFFFFF
    Private Const BlurTint As Integer = &H60FFFFFF

    '窗口样式（用于让系统识别为可 Snap 的标准窗口）
    Private Const GWL_STYLE As Integer = -16
    Private Const WS_THICKFRAME As Integer = &H40000
    Private Const WS_MAXIMIZEBOX As Integer = &H10000
    Private Const SWP_FRAMECHANGED As Integer = &H20
    Private Const SWP_NOMOVE As Integer = &H2
    Private Const SWP_NOSIZE As Integer = &H1
    Private Const SWP_NOZORDER As Integer = &H4
    Private Const WM_GETMINMAXINFO As Integer = &H24

#End Region

#Region "API 声明"

    <DllImport("user32.dll", SetLastError:=True)>
    Private Function SetWindowCompositionAttribute(hWnd As IntPtr, ByRef data As WindowCompositionAttributeData) As Boolean
    End Function

    <DllImport("dwmapi.dll", PreserveSig:=True)>
    Private Function DwmSetWindowAttribute(hWnd As IntPtr, attribute As Integer, ByRef value As Integer, size As Integer) As Integer
    End Function

    <DllImport("ntdll.dll", CharSet:=CharSet.Unicode)>
    Private Function RtlGetVersion(ByRef versionInfo As OSVersionInfoEx) As Integer
    End Function

    <DllImport("user32.dll", EntryPoint:="GetWindowLongPtrW", SetLastError:=True)>
    Private Function GetWindowLongPtr64(hWnd As IntPtr, index As Integer) As IntPtr
    End Function

    <DllImport("user32.dll", EntryPoint:="GetWindowLongW", SetLastError:=True)>
    Private Function GetWindowLong32(hWnd As IntPtr, index As Integer) As Integer
    End Function

    <DllImport("user32.dll", EntryPoint:="SetWindowLongPtrW", SetLastError:=True)>
    Private Function SetWindowLongPtr64(hWnd As IntPtr, index As Integer, value As IntPtr) As IntPtr
    End Function

    <DllImport("user32.dll", EntryPoint:="SetWindowLongW", SetLastError:=True)>
    Private Function SetWindowLong32(hWnd As IntPtr, index As Integer, value As Integer) As Integer
    End Function

    <DllImport("user32.dll", SetLastError:=True)>
    Private Function SetWindowPos(hWnd As IntPtr, hWndInsertAfter As IntPtr, x As Integer, y As Integer, cx As Integer, cy As Integer, flags As Integer) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Function MonitorFromWindow(hWnd As IntPtr, flags As Integer) As IntPtr
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Function GetMonitorInfo(hMonitor As IntPtr, ByRef lpmi As MonitorInfo) As Boolean
    End Function

    <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
    Private Structure MonitorInfo
        Public Size As Integer
        Public Monitor As RectApi
        Public WorkArea As RectApi
        Public Flags As Integer
        <MarshalAs(UnmanagedType.ByValTStr, SizeConst:=32)>
        Public DeviceName As String
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure RectApi
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

#End Region

    ''' <summary>真实系统主版本号（绕开 manifest 的兼容性伪装）。</summary>
    Private ReadOnly Property OsBuild As Integer
        Get
            Try
                Dim Info As New OSVersionInfoEx With {.OsVersionInfoSize = Marshal.SizeOf(GetType(OSVersionInfoEx))}
                If RtlGetVersion(Info) = 0 Then Return Info.BuildNumber
            Catch ex As Exception
                Logger.Warn(ex, "[WindowEffect] 读取系统版本失败")
            End Try
            Return 0
        End Get
    End Property

    ''' <summary>是否为 Windows 11（内部版本 22000+）。</summary>
    Public ReadOnly Property IsWin11 As Boolean
        Get
            Return OsBuild >= 22000
        End Get
    End Property

    ''' <summary>应用全部窗口特效。窗口 Loaded 后调用。</summary>
    Public Sub Apply(hWnd As IntPtr)
        If hWnd = IntPtr.Zero Then Return
        Dim Mode = CType(Settings.Get(Of Integer)("UiWindowEffect"), BackdropMode)
        Apply(hWnd, Mode)
    End Sub

    ''' <summary>对主窗口应用当前设置中的特效（供设置项 Changed 回调使用）。</summary>
    Public Sub ApplyToMain()
        Try
            If FrmMain Is Nothing OrElse Not FrmMain.IsLoaded Then Return
            Dim Hwnd As IntPtr = New System.Windows.Interop.WindowInteropHelper(FrmMain).Handle
            If Hwnd <> IntPtr.Zero Then Apply(Hwnd)
        Catch ex As Exception
            Logger.Warn(ex, "[WindowEffect] 刷新主窗口特效失败")
        End Try
    End Sub

    ''' <summary>按指定模式应用窗口特效。</summary>
    Public Sub Apply(hWnd As IntPtr, Mode As BackdropMode)
        If hWnd = IntPtr.Zero Then Return
        Logger.Info($"[WindowEffect] 应用特效：{Mode}，系统 Build {OsBuild}")

        '系统圆角：Win11 原生圆角，失败则沿用 PCL 自绘圆角（RectForm）
        Try
            If IsWin11 Then
                Dim Corner = DWMWCP_ROUND
                Dim Hr = DwmSetWindowAttribute(hWnd, DWMWA_WINDOW_CORNER_PREFERENCE, Corner, 4)
                Logger.Info($"[WindowEffect] 系统圆角结果：{Hr}")
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[WindowEffect] 设置系统圆角失败，沿用自绘圆角")
        End Try

        '背景材质
        Try
            Select Case Mode
                Case BackdropMode.Acrylic
                    If Not ApplyAccent(hWnd, ACCENT_ENABLE_ACRYLICBLURBEHIND, AcrylicTint) Then
                        Logger.Warn("[WindowEffect] 亚克力不可用，尝试 Win11 原生临时窗口材质")
                        ApplySystemBackdrop(hWnd, DWMSBT_TRANSIENTWINDOW)
                    End If
                Case BackdropMode.Blur
                    If Not ApplyAccent(hWnd, ACCENT_ENABLE_BLURBEHIND, BlurTint) Then
                        Logger.Warn("[WindowEffect] 毛玻璃不可用，降级为亚克力")
                        ApplyAccent(hWnd, ACCENT_ENABLE_ACRYLICBLURBEHIND, AcrylicTint)
                    End If
                Case BackdropMode.Mica
                    If Not ApplySystemBackdrop(hWnd, DWMSBT_MAINWINDOW) Then
                        Logger.Warn("[WindowEffect] Mica 不可用，降级为亚克力")
                        ApplyAccent(hWnd, ACCENT_ENABLE_ACRYLICBLURBEHIND, AcrylicTint)
                    End If
                Case Else
                    ApplyAccent(hWnd, ACCENT_DISABLED, 0)
            End Select
        Catch ex As Exception
            Logger.Warn(ex, "[WindowEffect] 应用背景材质失败，已跳过")
        End Try
    End Sub

    ''' <summary>用 SetWindowCompositionAttribute 应用亚克力 / 毛玻璃（兼容 Win10 1809+）。</summary>
    Private Function ApplyAccent(hWnd As IntPtr, State As Integer, Tint As Integer) As Boolean
        Dim Policy As New AccentPolicy With {
            .AccentState = State,
            .AccentFlags = 2,
            .GradientColor = Tint,
            .AnimationId = 0
        }
        Dim Ptr = Marshal.AllocHGlobal(Marshal.SizeOf(GetType(AccentPolicy)))
        Try
            Marshal.StructureToPtr(Policy, Ptr, False)
            Dim Data As New WindowCompositionAttributeData With {
                .Attribute = WCA_ACCENT_POLICY,
                .Data = Ptr,
                .Size = Marshal.SizeOf(GetType(AccentPolicy))
            }
            Dim Result = SetWindowCompositionAttribute(hWnd, Data)
            Logger.Info($"[WindowEffect] AccentState {State} 结果：{Result}")
            Return Result
        Finally
            Marshal.FreeHGlobal(Ptr)
        End Try
    End Function

    ''' <summary>
    ''' 让无边框窗口被系统识别为「可调整、可最大化」，从而支持 Snap 分屏（拖到屏幕边缘 / Win + 方向键）。
    ''' 只补样式位，不改变 PCL 自绘的边框与缩放逻辑。
    ''' </summary>
    Public Sub EnableSnap(hWnd As IntPtr)
        If hWnd = IntPtr.Zero Then Return
        Try
            Dim Style As IntPtr
            If IntPtr.Size = 8 Then
                Style = GetWindowLongPtr64(hWnd, GWL_STYLE)
                If Style <> IntPtr.Zero Then
                    Dim NewStyle = Style.ToInt64() Or WS_THICKFRAME Or WS_MAXIMIZEBOX
                    SetWindowLongPtr64(hWnd, GWL_STYLE, New IntPtr(NewStyle))
                End If
            Else
                Dim Style32 = GetWindowLong32(hWnd, GWL_STYLE)
                If Style32 <> 0 Then
                    SetWindowLong32(hWnd, GWL_STYLE, Style32 Or WS_THICKFRAME Or WS_MAXIMIZEBOX)
                End If
            End If
            '通知系统重新计算非客户区，否则样式位不会立即生效
            SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0,
                         SWP_NOMOVE Or SWP_NOSIZE Or SWP_NOZORDER Or SWP_FRAMECHANGED)
            Logger.Info("[WindowEffect] 已启用 Snap 分屏样式")
        Catch ex As Exception
            Logger.Warn(ex, "[WindowEffect] 启用 Snap 分屏失败")
        End Try
    End Sub

    ''' <summary>
    ''' 处理 WM_GETMINMAXINFO：限制 Snap 最大化时的尺寸为显示器工作区，
    ''' 避免无边框窗口最大化后盖住任务栏或超出屏幕。返回 True 表示已处理。
    ''' </summary>
    Public Function OnGetMinMaxInfo(hWnd As IntPtr, lParam As IntPtr) As Boolean
        If lParam = IntPtr.Zero Then Return False
        Try
            Dim Info As MinMaxInfo = CType(Marshal.PtrToStructure(lParam, GetType(MinMaxInfo)), MinMaxInfo)
            Dim Monitor = MonitorFromWindow(hWnd, 2) 'MONITOR_DEFAULTTONEAREST
            Dim MI As New MonitorInfo With {.Size = Marshal.SizeOf(GetType(MonitorInfo))}
            If Not GetMonitorInfo(Monitor, MI) Then Return False
            Info.MaxPosition.X = MI.WorkArea.Left
            Info.MaxPosition.Y = MI.WorkArea.Top
            Info.MaxSize.X = MI.WorkArea.Right - MI.WorkArea.Left
            Info.MaxSize.Y = MI.WorkArea.Bottom - MI.WorkArea.Top
            Marshal.StructureToPtr(Info, lParam, False)
            Return True
        Catch ex As Exception
            Logger.Warn(ex, "[WindowEffect] 处理最大化边界失败")
            Return False
        End Try
    End Function

    ''' <summary>用 DWMWA_SYSTEMBACKDROP_TYPE 应用 Win11 原生材质（Mica / Acrylic）。</summary>
    Private Function ApplySystemBackdrop(hWnd As IntPtr, BackdropType As Integer) As Boolean
        If Not IsWin11 Then Return False
        Try
            Dim Value = BackdropType
            Dim Hr = DwmSetWindowAttribute(hWnd, DWMWA_SYSTEMBACKDROP_TYPE, Value, 4)
            Logger.Info($"[WindowEffect] 系统材质 {BackdropType} 结果：{Hr}")
            Return Hr >= 0
        Catch ex As Exception
            Logger.Warn(ex, "[WindowEffect] 系统材质不可用")
            Return False
        End Try
    End Function

End Module
