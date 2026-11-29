Imports System.Runtime.InteropServices

''' <summary>
''' 【PCL TB】Windows Snap 分屏支持。
''' PCL 是无边框窗口（WindowStyle=None + ResizeMode=CanMinimize），WPF 初始化时不会给
''' 窗口 WS_THICKFRAME / WS_MAXIMIZEBOX 样式，因此系统不把它当作可吸附窗口，
''' 拖到屏幕边缘或用 Win + 方向键都无法分屏。
''' 本模块在窗口句柄创建后补上这两个样式位，并处理最大化边界，让无边框窗口也能像
''' PCL CE 一样支持 Snap。只处理分屏，不涉及圆角、亚克力等视觉效果。
''' </summary>
Module ModSnap

    Private Const GWL_STYLE As Integer = -16
    Private Const WS_THICKFRAME As Integer = &H40000
    Private Const WS_MAXIMIZEBOX As Integer = &H10000

    Private Const SWP_NOMOVE As Integer = &H2
    Private Const SWP_NOSIZE As Integer = &H1
    Private Const SWP_NOZORDER As Integer = &H4
    Private Const SWP_NOACTIVATE As Integer = &H10
    Private Const SWP_FRAMECHANGED As Integer = &H20
    Private Const WM_NCCALCSIZE As Integer = &H83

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

    <StructLayout(LayoutKind.Sequential)>
    Private Structure RectApi
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential, CharSet:=CharSet.Unicode)>
    Private Structure MonitorInfo
        Public Size As Integer
        Public Monitor As RectApi
        Public WorkArea As RectApi
        Public Flags As Integer
        <MarshalAs(UnmanagedType.ByValTStr, SizeConst:=32)>
        Public DeviceName As String
    End Structure

    '窗口样式是 32 位 DWORD，GetWindowLongW/SetWindowLongW 在 32/64 位进程下都可用
    <DllImport("user32.dll", EntryPoint:="GetWindowLongW", SetLastError:=True)>
    Private Function GetWindowLong(hWnd As IntPtr, nIndex As Integer) As Integer
    End Function

    <DllImport("user32.dll", EntryPoint:="SetWindowLongW", SetLastError:=True)>
    Private Function SetWindowLong(hWnd As IntPtr, nIndex As Integer, dwNewLong As Integer) As Integer
    End Function

    <DllImport("user32.dll", SetLastError:=True)>
    Private Function SetWindowPos(hWnd As IntPtr, hWndInsertAfter As IntPtr, x As Integer, y As Integer,
                                  cx As Integer, cy As Integer, uFlags As Integer) As Boolean
    End Function

    <DllImport("user32.dll")>
    Private Function MonitorFromWindow(hWnd As IntPtr, dwFlags As Integer) As IntPtr
    End Function

    <DllImport("user32.dll", CharSet:=CharSet.Unicode)>
    Private Function GetMonitorInfo(hMonitor As IntPtr, ByRef lpmi As MonitorInfo) As Boolean
    End Function

    ''' <summary>
    ''' 在窗口句柄创建后调用，补上让系统识别为「可吸附窗口」所需的样式位。
    ''' </summary>
    Public Sub Enable(hWnd As IntPtr)
        If hWnd = IntPtr.Zero Then Return
        Try
            Dim Style = GetWindowLong(hWnd, GWL_STYLE)
            If Style = 0 Then Return
            Dim NewStyle = Style Or WS_THICKFRAME Or WS_MAXIMIZEBOX
            If NewStyle <> Style Then
                SetWindowLong(hWnd, GWL_STYLE, NewStyle)
                SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0,
                             SWP_NOMOVE Or SWP_NOSIZE Or SWP_NOZORDER Or SWP_NOACTIVATE Or SWP_FRAMECHANGED)
            End If
            Logger.Info($"[Snap] 已启用分屏样式，原始 {Style:X}，当前 {NewStyle:X}")
        Catch ex As Exception
            Logger.Warn(ex, "[Snap] 启用分屏失败")
        End Try
    End Sub

    ''' <summary>
    ''' 获取窗口所在显示器的工作区（已转换为 WPF DIP），多显示器场景下比主屏更准确。
    ''' </summary>
    Public Function GetWorkAreaDip(hWnd As IntPtr) As Rect
        Try
            Dim Monitor = MonitorFromWindow(hWnd, 2)
            Dim MI As New MonitorInfo With {.Size = Marshal.SizeOf(GetType(MonitorInfo))}
            If GetMonitorInfo(Monitor, MI) Then
                Return New Rect(GetWPFSize(MI.WorkArea.Left), GetWPFSize(MI.WorkArea.Top),
                                GetWPFSize(MI.WorkArea.Right - MI.WorkArea.Left),
                                GetWPFSize(MI.WorkArea.Bottom - MI.WorkArea.Top))
            End If
        Catch ex As Exception
            Logger.Warn(ex, "[Snap] 读取显示器工作区失败")
        End Try
        Return Rect.Empty
    End Function

    ''' <summary>
    ''' 处理 WM_NCCALCSIZE：WS_THICKFRAME 会带来标准非客户区边框，
    ''' 无边框窗口需把客户区扩展为整个窗口，否则 Snap 后内容会偏移、露出后面的窗口。
    ''' </summary>
    Public Function OnNcCalcSize(wParam As IntPtr) As Boolean
        Return wParam <> IntPtr.Zero
    End Function

    ''' <summary>
    ''' 处理 WM_GETMINMAXINFO：把最大化尺寸限制在显示器工作区内，避免无边框窗口盖住任务栏。
    ''' 返回 True 表示已处理。
    ''' </summary>
    Public Function OnGetMinMaxInfo(hWnd As IntPtr, lParam As IntPtr) As Boolean
        If lParam = IntPtr.Zero Then Return False
        Try
            Dim Info = CType(Marshal.PtrToStructure(lParam, GetType(MinMaxInfo)), MinMaxInfo)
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
            Logger.Warn(ex, "[Snap] 处理最大化边界失败")
            Return False
        End Try
    End Function

End Module
