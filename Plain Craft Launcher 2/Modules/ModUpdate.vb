Imports System.Net
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>
''' 【PCL TB】自动更新模块：检查 GitHub Releases、展示更新日志、下载并替换自身。
''' 移植自 PCL FE，仓库改为 PECMD-pcl/PCL-TB。
''' </summary>
Public Module ModUpdate

    Private Const UpdateRepo As String = "PECMD-pcl/PCL-TB"
    Private Const UpdateApi As String = "https://api.github.com/repos/" & UpdateRepo & "/releases/latest"
    '【PCL TB】PRE 通道：取 releases 列表（含 prerelease），GitHub 按创建时间倒序
    Private Const UpdateApiAll As String = "https://api.github.com/repos/" & UpdateRepo & "/releases?per_page=10"
    Private ReadOnly UpdateMirrors As String() = {"https://ghfast.top/", "https://gh-proxy.com/", "https://ghproxy.net/"}

    Public Class UpdateRelease
        Public VersionName As String = ""
        Public Changelog As String = ""
        Public AssetName As String = ""
        Public AssetUrl As String = ""
        Public AssetSize As Long = 0
        Public IsInstaller As Boolean = False
    End Class

#Region "版本比较"

    Private Function ParseVersionParts(Ver As String) As Integer()
        Dim Parts As New List(Of Integer)
        '提取 -TBn 后缀作为第 4 位（TB1=1）
        Dim TbNum As Integer = 0
        Dim Idx As Integer = Ver.IndexOf("-TB", StringComparison.OrdinalIgnoreCase)
        If Idx >= 0 Then
            '【PCL TB】只取 -TB 后连续的数字，遇到 -PRE1 等后缀即停止，避免把 PRE1 的 1 也并进去（TB3-PRE1→31）
            Dim TbDigits As New Text.StringBuilder()
            Dim P As Integer = Idx + 3
            While P < Ver.Length AndAlso Char.IsDigit(Ver(P))
                TbDigits.Append(Ver(P))
                P += 1
            End While
            Integer.TryParse(TbDigits.ToString(), TbNum)
        End If
        Dim Core As String = If(Idx >= 0, Ver.Substring(0, Idx), Ver)
        For Each Seg As String In Core.Split("."c)
            Dim Num As Integer = 0
            Integer.TryParse(New String(Seg.Where(Function(c) Char.IsDigit(c)).ToArray()), Num)
            Parts.Add(Num)
        Next
        Do While Parts.Count < 3 : Parts.Add(0) : Loop
        Parts.Add(TbNum)
        '【PCL TB】第 6 位：预发布标记。正式版=1，PRE/快照=0。
        '这样正式版 TB3 会大于预发布 TB3-PRE1（PRE 用户能收到正式版更新），
        '同时 TB3-PRE1 仍大于 TB2（PRE 通道能提示老版本升级）。
        Parts.Add(If(Ver.IndexOf("-PRE", StringComparison.OrdinalIgnoreCase) >= 0, 0, 1))
        Return Parts.ToArray()
    End Function

    Private Function CompareVersion(NewVer As String, OldVer As String) As Integer
        Dim A = ParseVersionParts(NewVer), B = ParseVersionParts(OldVer)
        '【PCL TB】必须比较全部 5 位（主版本 4 段 + TB 号）。
        '此前只比到下标 3，导致 2.99.0.1-TB1 与 -TB2 被判为相等，永远扫不到更新。
        For i As Integer = 0 To Math.Min(A.Length, B.Length) - 1
            If A(i) <> B(i) Then Return If(A(i) > B(i), 1, -1)
        Next
        Return 0
    End Function

    Private Function CurrentVersionTag() As String
        Return VersionBaseName & "-TB" & TbPatch.ToString & VersionPreSuffix
    End Function

#End Region

#Region "检查更新"

    Private Function UpdateHttpGet(Url As String) As String
        Dim Req As HttpWebRequest = CType(WebRequest.Create(Url), HttpWebRequest)
        Req.UserAgent = "PCLTB-Updater"
        Req.Timeout = 8000
        Req.ReadWriteTimeout = 8000
        Req.AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate
        Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
            Using Reader As New IO.StreamReader(Resp.GetResponseStream(), Encoding.UTF8)
                Return Reader.ReadToEnd()
            End Using
        End Using
    End Function

    ' 清理单行 Markdown 标记（标题/列表/加粗/引用），保留纯文本。
    Private Function CleanMarkdownLine(Line As String) As String
        If Line Is Nothing Then Return ""
        Dim T As String = Line.Trim
        '标题：## / ### / #### 等（长的先判断）
        If T.StartsWith("####") Then
            T = T.Substring(4).TrimStart
        ElseIf T.StartsWith("###") Then
            T = T.Substring(3).TrimStart
        ElseIf T.StartsWith("##") Then
            T = T.Substring(2).TrimStart
        ElseIf T.StartsWith("# ") Then
            T = T.Substring(2).TrimStart
        End If
        '引用
        If T.StartsWith("> ") Then T = T.Substring(2).TrimStart
        '列表符号：- / * / + 或数字列表
        If T.StartsWith("- ") OrElse T.StartsWith("* ") OrElse T.StartsWith("+ ") Then
            T = "· " & T.Substring(2).TrimStart
        ElseIf T.Length > 2 AndAlso Char.IsDigit(T(0)) AndAlso T(1) = "."c AndAlso T(2) = " "c Then
            T = T.Substring(2)
        End If
        '加粗/斜体标记
        T = T.Replace("**", "").Replace("__", "").Replace("`", "")
        Return T.TrimEnd
    End Function

    Private Function FetchLatestRelease() As UpdateRelease
        '【PCL TB】根据更新通道选择 API：正式版用 latest（跳过 prerelease），PRE 版用 releases 列表（含测试版）
        Dim UsePre As Boolean = Settings.Get(Of Integer)("TbUpdateChannel") = 1
        Dim ApiUrl As String = If(UsePre, UpdateApiAll, UpdateApi)
        Dim Raw As String = Nothing
        For Each Prefix As String In (New String() {""}).Concat(UpdateMirrors)
            Try
                Raw = UpdateHttpGet(Prefix & ApiUrl)
                If Raw IsNot Nothing Then Exit For
            Catch ex As Exception
                Logger.Info($"[Update] {If(Prefix = "", "直连", Prefix)}获取失败：{ex.Message}")
            End Try
        Next
        If String.IsNullOrEmpty(Raw) Then Return Nothing
        Try
            Dim Json As JObject
            If UsePre Then
                '列表取第一项（最新发布，含 prerelease）
                Dim Arr = JArray.Parse(Raw)
                If Arr.Count = 0 Then Return Nothing
                Json = TryCast(Arr(0), JObject)
                If Json Is Nothing Then Return Nothing
            Else
                Json = JObject.Parse(Raw)
            End If
            Dim Tag As String = If(Json("tag_name")?.ToString, "").Trim.TrimStart("v"c, "V"c)
            If Tag = "" Then Return Nothing
            Dim Rel As New UpdateRelease With {.VersionName = Tag}
            Dim Body As String = If(Json("body")?.ToString, "")
            If Body.Length > 500 Then Body = Body.Substring(0, 500) & "……"
            '【PCL TB】轻量清理 Markdown，避免弹窗直接显示 ## / ### / - / ** 等源码符号
            Rel.Changelog = String.Join(vbCrLf, Body.Replace(vbCrLf, vbLf).Split(ControlChars.Lf).
                Select(Function(l) CleanMarkdownLine(l)).
                Where(Function(l) Not String.IsNullOrWhiteSpace(l)).Take(8))

            Dim Assets = TryCast(Json("assets"), JArray)
            If Assets IsNot Nothing Then
                Dim PkgAssets = Assets.Cast(Of JObject)().
                    Where(Function(a) If(a("name")?.ToString, "").ToLower.EndsWith(".exe") OrElse
                                      If(a("name")?.ToString, "").ToLower.EndsWith(".zip")).ToList
                '优先选 .exe（非安装包），其次 .zip（TB 的发布包）
                Dim Chosen = PkgAssets.FirstOrDefault(Function(a) If(a("name")?.ToString, "").ToLower.EndsWith(".exe") AndAlso Not IsInstallerName(a("name")?.ToString))
                If Chosen Is Nothing Then Chosen = PkgAssets.FirstOrDefault(Function(a) If(a("name")?.ToString, "").ToLower.EndsWith(".zip"))
                If Chosen Is Nothing Then Chosen = PkgAssets.FirstOrDefault()
                If Chosen IsNot Nothing Then
                    Rel.AssetName = Chosen("name")?.ToString
                    Rel.AssetUrl = Chosen("browser_download_url")?.ToString
                    Long.TryParse(Chosen("size")?.ToString, Rel.AssetSize)
                    Rel.IsInstaller = IsInstallerName(Rel.AssetName)
                End If
            End If
            If String.IsNullOrEmpty(Rel.AssetUrl) Then Rel.AssetUrl = $"https://github.com/{UpdateRepo}/releases"
            Return Rel
        Catch ex As Exception
            Logger.Warn(ex, "[Update] 解析版本信息失败")
            Return Nothing
        End Try
    End Function

    Private Function IsInstallerName(Name As String) As Boolean
        If String.IsNullOrEmpty(Name) Then Return False
        Name = Name.ToLower
        Return Name.Contains("setup") OrElse Name.Contains("install")
    End Function

    ''' <summary>启动时检查更新（后台，不打扰）。</summary>
    Public Sub CheckUpdateAtStartup()
        If BuildType = BuildTypes.Debug Then Return
        If Not Settings.Get(Of Boolean)("UiCheckUpdateAtStartup") Then Return
        RunInNewThread(
        Sub()
            Threading.Thread.Sleep(4000)
            Try
                Dim Release = FetchLatestRelease()
                If Release Is Nothing Then
                    Logger.Info("[Update] 无法获取版本信息，跳过")
                    Return
                End If
                If CompareVersion(Release.VersionName, CurrentVersionTag()) <= 0 Then
                    Logger.Info($"[Update] 已是最新版本（{CurrentVersionTag()}）")
                    Return
                End If
                AskUpdate(Release)
            Catch ex As Exception
                Logger.Warn(ex, "[Update] 检查更新失败")
            End Try
        End Sub, "TB Update Checker")
    End Sub

    ''' <summary>手动检查更新（设置页按钮调用）。</summary>
    Public Sub CheckUpdateManually()
        RunInNewThread(
        Sub()
            Try
                Dim Release = FetchLatestRelease()
                If Release Is Nothing Then
                    RunInUi(Sub() MyMsgBox("无法获取最新版本信息，请检查网络后重试。" & vbCrLf &
                                           $"也可前往 https://github.com/{UpdateRepo}/releases 查看。", "检查更新", IsWarn:=True))
                    Return
                End If
                If CompareVersion(Release.VersionName, CurrentVersionTag()) <= 0 Then
                    RunInUi(Sub() Hint($"当前版本 {CurrentVersionTag()} 已是最新版本！", HintType.Green))
                    Return
                End If
                AskUpdate(Release)
            Catch ex As Exception
                Logger.Warn(ex, "[Update] 手动检查更新失败")
                RunInUi(Sub() MyMsgBox("检查更新失败：" & ex.Message, "检查更新", IsWarn:=True))
            End Try
        End Sub, "TB Update Manual")
    End Sub

    Private Sub AskUpdate(Release As UpdateRelease)
        Dim Desc As String = ""
        If Not String.IsNullOrWhiteSpace(Release.Changelog) Then Desc = vbCrLf & vbCrLf & "更新内容：" & vbCrLf & Release.Changelog.Trim
        RunInUi(
        Sub()
            If MyMsgBox($"检测到新版本 {Release.VersionName}，当前版本 {CurrentVersionTag()}。" & vbCrLf &
                        "是否立即下载并更新？" & Desc, "发现新版本", "立即更新", "稍后") = 1 Then
                DownloadUpdate(Release)
            End If
        End Sub)
    End Sub

#End Region

#Region "下载与替换"

    Private UpdateProgressWindow As Window = Nothing
    Private UpdateProgressBar As ProgressBar = Nothing
    Private UpdateProgressLabel As TextBlock = Nothing

    Public Sub UpdateProgressShow(Title As String)
        RunInUi(Sub()
                    Try
                        If UpdateProgressWindow IsNot Nothing Then Return
                        Dim W As New Window With {
                            .Title = Title, .Width = 420, .Height = 150, .ResizeMode = ResizeMode.CanMinimize,
                            .WindowStyle = WindowStyle.SingleBorderWindow, .ShowInTaskbar = True,
                            .WindowStartupLocation = WindowStartupLocation.CenterOwner, .Background = Brushes.White}
                        If FrmMain IsNot Nothing AndAlso FrmMain.IsLoaded Then W.Owner = FrmMain
                        Dim Pan As New StackPanel With {.Margin = New Thickness(25, 24, 25, 20)}
                        UpdateProgressLabel = New TextBlock With {.Text = "正在准备下载…", .FontSize = 13}
                        UpdateProgressBar = New ProgressBar With {.Height = 9, .Margin = New Thickness(0, 14, 0, 0), .Minimum = 0, .Maximum = 100}
                        Pan.Children.Add(UpdateProgressLabel)
                        Pan.Children.Add(UpdateProgressBar)
                        W.Content = Pan
                        UpdateProgressWindow = W
                        W.Show()
                    Catch ex As Exception
                        Logger.Warn(ex, "[Update] 显示进度窗口失败")
                    End Try
                End Sub)
    End Sub

    Public Sub UpdateProgressSet(Percent As Integer, Text As String)
        RunInUi(Sub()
                    Try
                        If UpdateProgressBar Is Nothing Then Return
                        If Percent >= 0 Then UpdateProgressBar.Value = Math.Min(100, Percent)
                        If Text IsNot Nothing Then UpdateProgressLabel.Text = Text
                    Catch
                    End Try
                End Sub)
    End Sub

    Public Sub UpdateProgressClose()
        RunInUi(Sub()
                    Try : UpdateProgressWindow?.Close() : Catch : End Try
                    UpdateProgressWindow = Nothing
                    UpdateProgressBar = Nothing
                    UpdateProgressLabel = Nothing
                End Sub)
    End Sub

    Public Function UpdateDownloadFile(Url As String, Target As String) As Boolean
        For Each Prefix As String In (New String() {""}).Concat(UpdateMirrors)
            Dim TempFile As String = Target & ".part"
            Dim SourceText As String = If(Prefix = "", "直连", Prefix.TrimEnd("/"c))
            Try
                Dim Req As HttpWebRequest = CType(WebRequest.Create(Prefix & Url), HttpWebRequest)
                Req.UserAgent = "PCLTB-Updater"
                Req.Timeout = 20000
                Req.ReadWriteTimeout = 60000
                Req.AllowAutoRedirect = True
                Using Resp As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
                    Dim Total As Long = Resp.ContentLength
                    Dim Done As Long = 0
                    UpdateProgressSet(0, $"正在从 {SourceText} 下载…")
                    Using Input As IO.Stream = Resp.GetResponseStream(), Output As New IO.FileStream(TempFile, IO.FileMode.Create, IO.FileAccess.Write)
                        Dim Buffer(8191) As Byte
                        Do
                            Dim Count As Integer = Input.Read(Buffer, 0, Buffer.Length)
                            If Count <= 0 Then Exit Do
                            Output.Write(Buffer, 0, Count)
                            Done += Count
                            If Total > 0 Then
                                UpdateProgressSet(CInt(Math.Floor(Done * 100.0 / Total)), $"正在从 {SourceText} 下载… {Math.Round(Done / 1048576.0, 1)} / {Math.Round(Total / 1048576.0, 1)} MB")
                            Else
                                UpdateProgressSet(-1, $"正在从 {SourceText} 下载… 已下载 {Math.Round(Done / 1048576.0, 1)} MB")
                            End If
                        Loop
                    End Using
                End Using
                If IO.File.Exists(Target) Then IO.File.Delete(Target)
                IO.File.Move(TempFile, Target)
                Return True
            Catch ex As Exception
                Logger.Warn(ex, $"[Update] 从 {SourceText} 下载失败")
                Try
                    If IO.File.Exists(TempFile) Then IO.File.Delete(TempFile)
                Catch
                End Try
            End Try
        Next
        Return False
    End Function

    Private Sub DownloadUpdate(Release As UpdateRelease)
        If String.IsNullOrEmpty(Release.AssetName) Then
            If MyMsgBox($"发现新版本 {Release.VersionName}，但没有提供可下载的程序文件。" & vbCrLf & "是否打开 GitHub 页面手动下载？", "发现新版本", "打开页面", "稍后") = 1 Then
                OpenWebsite($"https://github.com/{UpdateRepo}/releases")
            End If
            Return
        End If
        RunInNewThread(
        Sub()
            Try
                UpdateProgressShow("正在下载更新")
                Dim Dir As String = IO.Path.Combine(PathTemp, "Update")
                IO.Directory.CreateDirectory(Dir)
                Dim Target As String = IO.Path.Combine(Dir, Release.AssetName)
                If Not UpdateDownloadFile(Release.AssetUrl, Target) Then Throw New Exception("所有下载源均失败")
                UpdateProgressSet(100, "下载完成")
                Dim Info As New IO.FileInfo(Target)
                If Info.Length < 512 * 1024 Then Throw New Exception($"文件只有 {Info.Length} 字节，可能不是有效的更新包")
                '【PCL TB】zip 包先解压出 exe
                If Target.ToLower.EndsWith(".zip") Then
                    UpdateProgressSet(100, "正在解压更新包…")
                    Dim ExtractDir As String = IO.Path.Combine(Dir, "Extracted")
                    If IO.Directory.Exists(ExtractDir) Then IO.Directory.Delete(ExtractDir, True)
                    IO.Directory.CreateDirectory(ExtractDir)
                    IO.Compression.ZipFile.ExtractToDirectory(Target, ExtractDir)
                    Dim ExeFiles = IO.Directory.GetFiles(ExtractDir, "*.exe", IO.SearchOption.AllDirectories)
                    If ExeFiles.Length = 0 Then Throw New Exception("更新包内没有找到 exe 文件")
                    Target = ExeFiles.First
                End If
                RunInUi(
                Sub()
                    UpdateProgressClose()
                    If Release.IsInstaller Then
                        If MyMsgBox("更新包已下载，将启动安装程序。", "更新就绪", "启动安装程序", "稍后") = 1 Then
                            Diagnostics.Process.Start(Target)
                            Application.Current.Shutdown()
                        End If
                    Else
                        If MyMsgBox("更新包已下载，是否立即替换当前版本并重启？", "更新就绪", "立即重启更新", "稍后") = 1 Then
                            RunSelfUpdate(Target)
                        End If
                    End If
                End Sub)
            Catch ex As Exception
                UpdateProgressClose()
                Logger.Warn(ex, "[Update] 下载更新包失败")
                RunInUi(Sub() MyMsgBox("更新包下载失败：" & ex.Message & vbCrLf & $"可前往 https://github.com/{UpdateRepo}/releases 手动下载。", "更新失败", IsWarn:=True))
            End Try
        End Sub, "TB Update Downloader")
    End Sub

    Private Sub RunSelfUpdate(NewExe As String)
        Try
            Dim CurExe As String = PathExe
            Dim RunnerDir As String = IO.Path.Combine(PathTemp, "Update")
            IO.Directory.CreateDirectory(RunnerDir)
            Dim Runner As String = IO.Path.Combine(RunnerDir, "PCLTBUpdateRunner.exe")
            IO.File.Copy(CurExe, Runner, True)
            Dim Args As String = $"--update ""{CurExe}"" ""{NewExe}"" {Diagnostics.Process.GetCurrentProcess().Id} 1"
            Dim Info As New Diagnostics.ProcessStartInfo(Runner, Args) With {
                .CreateNoWindow = True, .UseShellExecute = False, .WorkingDirectory = RunnerDir}
            Info.EnvironmentVariables("PCL_UPDATE_OLD") = CurExe
            Info.EnvironmentVariables("PCL_UPDATE_NEW") = NewExe
            Info.EnvironmentVariables("PCL_UPDATE_PID") = Diagnostics.Process.GetCurrentProcess().Id.ToString
            Info.EnvironmentVariables("PCL_UPDATE_SELF") = Runner
            Info.EnvironmentVariables("PCL_UPDATE_RESTART") = "1"
            Try
                Diagnostics.Process.Start(Info)
            Catch ex As Exception
                Diagnostics.Process.Start(New Diagnostics.ProcessStartInfo(Runner, Args) With {
                    .UseShellExecute = True, .Verb = "runas", .WorkingDirectory = RunnerDir})
            End Try
            FormMain.EndProgramForce()
        Catch ex As Exception
            Logger.Warn(ex, "[Update] 启动自更新失败")
            MyMsgBox("自动替换失败：" & ex.Message & vbCrLf & $"请手动下载覆盖：https://github.com/{UpdateRepo}/releases", "更新失败", IsWarn:=True)
        End Try
    End Sub

    ''' <summary>由 --update 参数触发的替换进程调用。</summary>
    Public Sub RunReplaceFromArgs(Args As String())
        If Args Is Nothing OrElse Args.Length < 4 Then Return
        Dim OldPath = Args(0), NewPath = Args(1), OldPid = Args(2)
        Dim Restart As Boolean = If(Args.Length >= 4, Args(3) = "1", False)
        Dim StartTime = Now
        Dim Deadline = StartTime.AddSeconds(60)
        Try
            Dim P = Diagnostics.Process.GetProcessById(CInt(OldPid))
            P.WaitForExit(Math.Max(1000, CInt((Deadline - Now).TotalMilliseconds)))
        Catch
        End Try
        Dim Replaced As Boolean = False
        Dim Backup As String = ""
        If IO.File.Exists(NewPath) Then
            Do While Now < Deadline
                Try
                    IO.File.Copy(NewPath, OldPath, True)
                    Replaced = True
                    Exit Do
                Catch ex As Exception
                    If String.IsNullOrEmpty(Backup) Then
                        Backup = OldPath & ".old"
                        Try
                            If IO.File.Exists(OldPath) Then IO.File.Move(OldPath, Backup)
                            IO.File.Copy(NewPath, OldPath, True)
                            Replaced = True
                            Exit Do
                        Catch
                            Try
                                If IO.File.Exists(Backup) AndAlso Not IO.File.Exists(OldPath) Then IO.File.Move(Backup, OldPath)
                            Catch
                            End Try
                            Backup = ""
                        End Try
                    End If
                    Threading.Thread.Sleep(300)
                End Try
            Loop
        End If
        If Replaced Then
            Try : IO.File.Delete(NewPath) : Catch : End Try
            If Not String.IsNullOrEmpty(Backup) Then Try : IO.File.Delete(Backup) : Catch : End Try
            If Restart AndAlso IO.File.Exists(OldPath) Then
                Diagnostics.Process.Start(New Diagnostics.ProcessStartInfo(OldPath) With {
                    .UseShellExecute = True, .WorkingDirectory = IO.Path.GetDirectoryName(OldPath)})
            End If
            Environment.Exit(0)
        End If
        Environment.Exit(1)
    End Sub

#End Region

End Module
