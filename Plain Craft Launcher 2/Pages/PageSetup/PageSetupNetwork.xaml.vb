''' <summary>
''' 网络设置页：HTTP/SOCKS 代理（禁用/跟随系统/自定义）+ DoH 实验开关。
''' 代理设置保存在 Settings，由 ModNet 的 HttpClientHandler 读取。
''' </summary>
Public Class PageSetupNetwork

    Private Sub Page_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        '读取设置
        Dim T = Settings.Get(Of Integer)("NetworkProxyType")
        Select Case T
            Case 1 : RadioProxy1.IsChecked = True
            Case 2 : RadioProxy2.IsChecked = True
            Case Else : RadioProxy0.IsChecked = True
        End Select
        TextProxyAddress.Text = Settings.Get(Of String)("NetworkProxyAddress")
        TextProxyUser.Text = Settings.Get(Of String)("NetworkProxyUser")
        TextProxyPassword.Password = Settings.Get(Of String)("NetworkProxyPassword")
        CheckDoh.IsChecked = Settings.Get(Of Boolean)("NetworkEnableDoh")
    End Sub

    Private Sub BtnApply_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnApply.Click
        Dim T = If(RadioProxy2.IsChecked, 2, If(RadioProxy1.IsChecked, 1, 0))
        Dim Addr = TextProxyAddress.Text.Trim()
        If T = 2 AndAlso Addr = "" Then
            Hint("自定义代理需要填写代理地址", HintType.Yellow)
            Return
        End If
        Settings.Set("NetworkProxyType", T)
        Settings.Set("NetworkProxyAddress", Addr)
        Settings.Set("NetworkProxyUser", TextProxyUser.Text.Trim())
        Settings.Set("NetworkProxyPassword", TextProxyPassword.Password)
        Settings.Set("NetworkEnableDoh", CheckDoh.IsChecked)
        Hint("网络设置已保存。" & If(T = 2, "代理将在下次网络请求时生效。", "重启启动器后完全生效。"), HintType.Green)
    End Sub

End Class
