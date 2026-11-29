Imports System.Runtime.InteropServices

''' <summary>
''' 【PCL TB】窗口亚克力 / 半透明背景效果。
''' 只通过 DWM 合成层 API（SetWindowCompositionAttribute）给窗口加背景模糊，
''' 不改变窗口样式、不启用 WindowChrome、不改动任何控件与标题栏，
''' 因此 PCL 原有的半透明观感、入场动画、自绘阴影与标题栏操作都完全不受影响。
''' 系统不支持时静默跳过。
''' </summary>
Module ModBackdrop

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

    Private Const WCA_ACCENT_POLICY As Integer = 19
    Private Const ACCENT_ENABLE_BLURBEHIND As Integer = 3
    Private Const ACCENT_ENABLE_ACRYLICBLURBEHIND As Integer = 4

    '着色为 ABGR：低透明度白，只提供轻微提亮，不遮挡 PCL 原有内容
    Private Const AcrylicTint As Integer = &H30FFFFFF
    Private Const BlurTint As Integer = &H60FFFFFF

    <DllImport("user32.dll", SetLastError:=True)>
    Private Function SetWindowCompositionAttribute(hWnd As IntPtr, ByRef data As WindowCompositionAttributeData) As Boolean
    End Function

    ''' <summary>给窗口应用亚克力背景（默认）。</summary>
    Public Sub Apply(hWnd As IntPtr)
        ApplyPolicy(hWnd, ACCENT_ENABLE_ACRYLICBLURBEHIND, AcrylicTint, "亚克力")
    End Sub

    ''' <summary>给窗口应用毛玻璃背景（模糊更强）。</summary>
    Public Sub ApplyBlur(hWnd As IntPtr)
        ApplyPolicy(hWnd, ACCENT_ENABLE_BLURBEHIND, BlurTint, "毛玻璃")
    End Sub

    Private Sub ApplyPolicy(hWnd As IntPtr, State As Integer, Tint As Integer, Name As String)
        If hWnd = IntPtr.Zero Then Return
        Try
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
                Dim Ok = SetWindowCompositionAttribute(hWnd, Data)
                Logger.Info($"[Backdrop] {Name}背景应用结果：{Ok}")
            Finally
                Marshal.FreeHGlobal(Ptr)
            End Try
        Catch ex As Exception
            Logger.Warn(ex, $"[Backdrop] {Name}背景不可用，已跳过")
        End Try
    End Sub

End Module
