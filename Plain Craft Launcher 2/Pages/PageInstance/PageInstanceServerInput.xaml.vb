Public Class PageInstanceServerInput

    Public Property ResultName As String = ""
    Public Property ResultAddress As String = ""
    Public Property ResultPort As Integer = 25565

    Private CurrentStep As Integer = 1

    Public Sub New()
        InitializeComponent()
    End Sub

    ''' <summary>编辑模式：预填现有值。</summary>
    Public Sub New(Name As String, Address As String, Port As Integer)
        Me.New()
        TextName.Text = Name
        TextAddress.Text = Address
        TextPort.Text = Port.ToString()
    End Sub

    Private Sub BtnOk_Click(sender As Object, e As RoutedEventArgs)
        If CurrentStep = 1 Then
            '第一步：校验名称，进入第二步
            If TextName.Text.Trim() = "" Then
                Hint("请输入服务器名称", HintType.Red)
                Return
            End If
            ResultName = TextName.Text.Trim()
            PanStep1.Visibility = Visibility.Collapsed
            PanStep2.Visibility = Visibility.Visible
            CurrentStep = 2
        Else
            '第二步：校验地址，关闭窗口
            If TextAddress.Text.Trim() = "" Then
                Hint("请输入服务器地址", HintType.Red)
                Return
            End If
            ResultAddress = TextAddress.Text.Trim()
            If Not Integer.TryParse(TextPort.Text.Trim(), ResultPort) Then ResultPort = 25565
            DialogResult = True
            Close()
        End If
    End Sub

    Private Sub BtnCancel_Click(sender As Object, e As RoutedEventArgs)
        DialogResult = False
        Close()
    End Sub

End Class
