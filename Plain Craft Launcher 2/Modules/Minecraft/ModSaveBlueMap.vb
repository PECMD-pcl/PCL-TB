Imports System.Diagnostics
Imports System.IO
Imports System.Management
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Runtime.InteropServices




Public Module ModSaveBlueMap

    Public Const BlueMapVersion As String = "5.29"

    Private ReadOnly ServerProcesses As New Dictionary(Of String, Process)(StringComparer.OrdinalIgnoreCase)
    Private CleanupRegistered As Boolean

    Public ReadOnly Property BlueMapJarPath As String
        Get
            Return Paths.Base & "PCL\Cache\BlueMap\bluemap-" & BlueMapVersion & "-cli.jar"
        End Get
    End Property

    Private Const BlueMapMinMinorVersion As Integer = 13

    Private ReadOnly JavaPathCache As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Function GetShortPathNameW(lpszLongPath As String, lpszShortPath As StringBuilder, cchBuffer As Integer) As Integer
    End Function

    Private Function ContainsNonAscii(Value As String) As Boolean
        If String.IsNullOrEmpty(Value) Then Return False
        For Each C As Char In Value
            If AscW(C) > 127 Then Return True
        Next
        Return False
    End Function

    
    Private Function GetAsciiBaseDir() As String
        Dim Candidates As String() = {
            IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PCL\BlueMapLinks\"),
            IO.Path.Combine(IO.Path.GetPathRoot(Environment.SystemDirectory), "PCLBlueMapLinks\")
        }
        For Each Candidate As String In Candidates
            Try
                If ContainsNonAscii(Candidate) Then Continue For
                IO.Directory.CreateDirectory(Candidate)
                Return Candidate
            Catch ex As Exception
                Logger.Warn(ex, $"无法创建 BlueMap 临时目录：{Candidate}")
            End Try
        Next
        Return Nothing
    End Function

    Private Function GetPathHash(Value As String) As String
        Using Md5 As MD5 = MD5.Create()
            Return BitConverter.ToString(Md5.ComputeHash(Encoding.UTF8.GetBytes(Value.ToLowerInvariant()))).Replace("-", "")
        End Using
    End Function

    
    
    
    Public Function ToJavaPath(Value As String) As String
        If String.IsNullOrEmpty(Value) OrElse Not ContainsNonAscii(Value) Then Return Value
        SyncLock JavaPathCache
            Dim Cached As String = Nothing
            If JavaPathCache.TryGetValue(Value, Cached) AndAlso (IO.File.Exists(Cached) OrElse IO.Directory.Exists(Cached)) Then Return Cached
        End SyncLock

        Dim Result As String = Value
        Try
            Dim Trimmed As String = Value.TrimEnd("\"c)
            Dim Builder As New StringBuilder(1024)
            If Trimmed <> "" AndAlso GetShortPathNameW(Trimmed, Builder, Builder.Capacity) > 0 Then
                Dim ShortPath As String = Builder.ToString()
                If Not ContainsNonAscii(ShortPath) Then
                    If Value.EndsWith("\", StringComparison.Ordinal) Then ShortPath &= "\"
                    Result = ShortPath
                End If
            End If
        Catch ex As Exception
            Logger.Warn(ex, "获取 8.3 短路径失败")
        End Try

        If ContainsNonAscii(Result) AndAlso IO.Directory.Exists(Value) Then
            Dim Linked As String = TryCreateJunction(Value)
            If Not String.IsNullOrEmpty(Linked) Then Result = Linked & "\"
        End If

        If Not ContainsNonAscii(Result) Then
            SyncLock JavaPathCache
                JavaPathCache(Value) = Result
            End SyncLock
        End If
        Return Result
    End Function

    Private Function TryCreateJunction(Target As String) As String
        Try
            Dim BaseDir As String = GetAsciiBaseDir()
            If String.IsNullOrEmpty(BaseDir) Then Return Nothing
            Dim Link As String = IO.Path.Combine(BaseDir, "d" & GetPathHash(Target).Substring(0, 12))
            If IO.Directory.Exists(Link) Then Return Link
            Dim Psi As New ProcessStartInfo("cmd.exe", $"/c mklink /J ""{Link}"" ""{Target.TrimEnd("\"c)}""") With {
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True}
            Using P As Process = Process.Start(Psi)
                Dim OutTask = P.StandardOutput.ReadToEndAsync()
                Dim ErrTask = P.StandardError.ReadToEndAsync()
                If Not P.WaitForExit(10000) Then
                    Try
                        P.Kill()
                    Catch
                    End Try
                    Logger.Warn($"创建目录联接超时：{Target}")
                    Return Nothing
                End If
                If P.ExitCode <> 0 Then
                    Logger.Warn($"创建目录联接失败（退出码 {P.ExitCode}）：{Target}，{ErrTask.Result.Trim()}")
                    Return Nothing
                End If
            End Using
            If IO.Directory.Exists(Link) Then
                Logger.Info($"已为中文路径创建 ASCII 目录联接：{Target} -> {Link}")
                Return Link
            End If
        Catch ex As Exception
            Logger.Warn(ex, $"创建目录联接失败：{Target}")
        End Try
        Return Nothing
    End Function

    Private Function EnsureAsciiJarPath() As String
        If Not ContainsNonAscii(BlueMapJarPath) Then Return BlueMapJarPath
        Try
            Dim BaseDir As String = GetAsciiBaseDir()
            If String.IsNullOrEmpty(BaseDir) Then Return BlueMapJarPath
            Dim Target As String = IO.Path.Combine(BaseDir, "bluemap-" & BlueMapVersion & "-cli.jar")
            Dim SourceInfo As New FileInfo(BlueMapJarPath)
            If Not IO.File.Exists(Target) OrElse New FileInfo(Target).Length <> SourceInfo.Length Then
                IO.File.Copy(BlueMapJarPath, Target, True)
            End If
            Return Target
        Catch ex As Exception
            Logger.Warn(ex, "复制 BlueMap CLI 到 ASCII 路径失败")
            Return BlueMapJarPath
        End Try
    End Function

    Private Function IsVersionTooOld(VersionText As String) As Boolean
        If String.IsNullOrEmpty(VersionText) Then Return False
        Dim M As Match = Regex.Match(VersionText, "^(\d+)\.(\d+)")
        If Not M.Success Then Return False
        Dim Major As Integer = CInt(M.Groups(1).Value)
        Dim Minor As Integer = CInt(M.Groups(2).Value)
        If Major = 1 Then Return Minor < BlueMapMinMinorVersion
        Return False
    End Function

    
    
    
    Public Function PrepareJar() As Boolean
        If IsValidJar(BlueMapJarPath) Then Return True
        DirectoryUtils.Create(PathUtils.RemoveLastPart(BlueMapJarPath))
        Logger.Info($"开始下载 BlueMap CLI v{BlueMapVersion}")
        Dim DirectUrl As String = $"https://github.com/BlueMap-Minecraft/BlueMap/releases/download/v{BlueMapVersion}/bluemap-{BlueMapVersion}-cli.jar"
        Dim Urls As String() = {
            "https://gh-proxy.com/" & DirectUrl,
            "https://ghproxy.net/" & DirectUrl,
            DirectUrl
        }
        For Each Url As String In Urls
            Try
                Logger.Info($"尝试下载 BlueMap CLI：{Url}")
                NetDownloadByClient(Url, BlueMapJarPath, True)
                If IsValidJar(BlueMapJarPath) Then Return True
                Logger.Warn($"下载到的 BlueMap CLI 不完整，尝试下一个源：{Url}")
            Catch ex As Exception
                Logger.Warn(ex, $"从该源下载 BlueMap CLI 失败：{Url}")
            End Try
            FileUtils.Delete(BlueMapJarPath)
        Next
        Return False
    End Function

    Private Function IsValidJar(FileName As String) As Boolean
        Try
            If Not FileUtils.Exists(FileName) Then Return False
            If New FileInfo(FileName).Length < 4000000 Then Return False
            Using Strm As New FileStream(FileName, FileMode.Open, FileAccess.Read)
                Return Strm.ReadByte() = &H50 AndAlso Strm.ReadByte() = &H4B 
            End Using
        Catch
            Return False
        End Try
    End Function

    
    
    
    Public Sub PrepareClientJar(Root As String, VersionText As String)
        Try
            If String.IsNullOrEmpty(VersionText) OrElse VersionText = "Unknown" Then Return
            Dim Target As String = Root & "data\minecraft-client-" & VersionText & ".jar"
            If FileUtils.Exists(Target) AndAlso New FileInfo(Target).Length > 1000000 Then Return
            DirectoryUtils.Create(Root & "data\")
            Logger.Info($"正在通过镜像下载 Minecraft {VersionText} 客户端资源")
            NetDownloadByClient($"https://bmclapi2.bangbang93.com/version/{VersionText}/client", Target, True)
            If Not FileUtils.Exists(Target) OrElse New FileInfo(Target).Length < 1000000 Then FileUtils.Delete(Target)
        Catch ex As Exception
            Logger.Warn(ex, "通过镜像下载 Minecraft 客户端资源失败，将交由 BlueMap 自行下载")
            Try
                FileUtils.Delete(Root & "data\minecraft-client-" & VersionText & ".jar")
            Catch
            End Try
        End Try
    End Sub

    
    
    
    Public Function GetJavaExe() As String
        Dim Best As Java = Nothing
        For Each Candidate In Configs.JavaList.Get()
            If Candidate.Version IsNot Nothing AndAlso Candidate.Version.Major >= 21 Then
                If Best Is Nothing OrElse Candidate.Version > Best.Version Then Best = Candidate
            End If
        Next
        If Best IsNot Nothing AndAlso FileUtils.Exists(Best.JavaExePath) Then Return Best.JavaExePath
        Return "java"
    End Function

    
    
    
    Public Sub EnsureWebViewLoader()
        Try
            ExtractResources(PathPure.Value & "WebView2Loader.dll", "WebView2Loader")
        Catch ex As Exception
            Logger.Warn(ex, "提取 WebView2Loader 失败")
        End Try
    End Sub

    Public Function GetRoot(Info As ModSave.SaveInfo) As String
        Using Md5 As MD5 = MD5.Create()
            Dim Hash As String = BitConverter.ToString(Md5.ComputeHash(Encoding.UTF8.GetBytes(Info.Path.ToLowerInvariant()))).Replace("-", "")
            Return Paths.Base & "PCL\Cache\BlueMap\Maps\" & Hash.Substring(0, 16) & "\"
        End Using
    End Function

    
    
    
    Private Sub WriteConfigs(Info As ModSave.SaveInfo, Root As String, Instance As McInstance)
        DirectoryUtils.Create(Root & "config\maps\")
        DirectoryUtils.Create(Root & "config\storages\")
        Dim Radius As Integer = Math.Min(Math.Max(GetIntSetting("BlueMapRenderRadius", 512), 64), 2048)
        Dim Threads As Integer = Math.Min(Math.Max(GetIntSetting("BlueMapThreads", 2), 1), 16)
        Dim Hires As Boolean = GetIntSetting("BlueMapQuality", 0) = 0
        FileUtils.Write(Root & "config\core.conf",
            "accept-download: true" & vbCrLf &
            "data: ""data""" & vbCrLf &
            $"render-thread-count: {Threads}" & vbCrLf &
            "metrics: false" & vbCrLf)
        FileUtils.Write(Root & "config\webapp.conf",
            "enabled: true" & vbCrLf &
            "webroot: ""web""" & vbCrLf &
            "update-settings-file: true" & vbCrLf)
        FileUtils.Write(Root & "config\storages\file.conf",
            "storage-type: file" & vbCrLf &
            "root: ""web/maps""" & vbCrLf &
            "compression: gzip" & vbCrLf)
        Dim Name As String = Info.Name.Replace("\", "\\").Replace("""", "\""")
        Dim WorldPath As String = ToJavaPath(Info.Path).Replace("\", "/")
        FileUtils.Write(Root & "config\maps\map.conf",
            $"world: ""{WorldPath}""{vbCrLf}" &
            "dimension: ""minecraft:overworld""" & vbCrLf &
            $"name: ""{Name}""{vbCrLf}" &
            "sorting: 0" & vbCrLf &
            $"start-pos: {{ x: {Info.SpawnX}, z: {Info.SpawnZ} }}{vbCrLf}" &
            $"enable-hires: {Hires.ToString().ToLowerInvariant()}{vbCrLf}" &
            "storage: ""file""" & vbCrLf &
            "render-mask: [" & vbCrLf & "  {" & vbCrLf &
            $"    min-x: {-Radius}" & vbCrLf & $"    max-x: {Radius}" & vbCrLf &
            $"    min-z: {-Radius}" & vbCrLf & $"    max-z: {Radius}" & vbCrLf &
            "  }" & vbCrLf & "]" & vbCrLf)
    End Sub

    Private Function GetIntSetting(Key As String, DefaultValue As Integer) As Integer
        Try
            Return Settings.Get(Of Integer)(Key)
        Catch
            Return DefaultValue
        End Try
    End Function

    Private Function GetBoolSetting(Key As String, DefaultValue As Boolean) As Boolean
        Try
            Return Settings.Get(Of Boolean)(Key)
        Catch
            Return DefaultValue
        End Try
    End Function

    
    
    
    Public Function RenderSave(Info As ModSave.SaveInfo, JavaExe As String, Instance As McInstance,
                               Optional OnProgress As Action(Of String) = Nothing,
                               Optional CancellationToken As Threading.CancellationToken = Nothing) As String
        Dim Root As String = GetRoot(Info)
        If Not IO.Directory.Exists(Info.Path) Then Throw New Exception($"存档文件夹不存在或无法访问：{Info.Path}")
        Dim Marker As String = $"{Info.LastPlayedTicks}|{Info.SizeBytes}"
        Dim MarkerFile As String = Root & "render.marker"
        If GetBoolSetting("BlueMapIncremental", True) AndAlso FileUtils.Exists(Root & "web\settings.json") AndAlso
           FileUtils.Exists(MarkerFile) AndAlso FileUtils.ReadAsString(MarkerFile) = Marker Then
            Logger.Info($"存档未变化，跳过 BlueMap 渲染：{Info.Path}")
            If OnProgress IsNot Nothing Then OnProgress("存档未变化，直接打开上次渲染的地图")
            Return Root & "web\"
        End If

        WriteConfigs(Info, Root, Instance)
        Dim VersionText As String = If(Instance?.Version?.VanillaName, "1.21.11")
        If IsVersionTooOld(VersionText) Then
            Throw New Exception($"当前版本 {VersionText} 低于 BlueMap 要求的最低版本 1.{BlueMapMinMinorVersion}，无法使用 3D 地图渲染。")
        End If
        If Not IsJavaAtLeast21(JavaExe) Then
            Throw New Exception("3D 地图渲染需要 Java 21 或更高版本，请在「设置 → 启动选项」中安装或选择 Java 21 后重试。")
        End If
        PrepareClientJar(Root, VersionText)
        Dim ModsFolder As String = If(Instance Is Nothing OrElse String.IsNullOrEmpty(Instance.PathIndie), "", Instance.PathIndie & "mods")
        Dim HasMods As Boolean = ModsFolder <> "" AndAlso DirectoryUtils.Exists(ModsFolder)

        Dim WebRoot As String
        Try
            RunBlueMap(JavaExe, Root, VersionText, If(HasMods, ToJavaPath(ModsFolder), ""), OnProgress, CancellationToken)
            WebRoot = Root & "web\"
        Catch ex As Exception When HasMods AndAlso Not TypeOf ex Is System.OperationCanceledException
            Logger.Warn(ex, "带模组资源渲染失败，改为仅渲染原版方块后重试")
            If OnProgress IsNot Nothing Then OnProgress("模组资源加载失败，正在改为仅渲染原版方块…")
            RunBlueMap(JavaExe, Root, VersionText, "", OnProgress, CancellationToken)
            WebRoot = Root & "web\"
        End Try
        FileUtils.Write(MarkerFile, Marker)
        Return WebRoot
    End Function

    Private Sub RunBlueMap(JavaExe As String, Root As String, VersionText As String, ModsPath As String, OnProgress As Action(Of String), CancellationToken As Threading.CancellationToken)
        Dim Args As String = $"-jar ""{EnsureAsciiJarPath()}"" -c ""{ToJavaPath(Root & "config")}"" -v {VersionText} -r -g"
        If Not String.IsNullOrEmpty(ModsPath) Then Args &= $" -n ""{ModsPath}"""
        Logger.Info($"BlueMap 渲染：{Args}")
        Dim Tail As New List(Of String)
        Dim OnLine As Action(Of String) =
            Sub(Line As String)
                HandleLine(Line, OnProgress)
                If String.IsNullOrWhiteSpace(Line) Then Return
                SyncLock Tail
                    Tail.Add(Line.Trim())
                    If Tail.Count > 40 Then Tail.RemoveAt(0)
                End SyncLock
            End Sub
        Using P As New Process()
            P.StartInfo.FileName = JavaExe
            P.StartInfo.Arguments = Args
            P.StartInfo.WorkingDirectory = ToJavaPath(Root)
            P.StartInfo.UseShellExecute = False
            P.StartInfo.CreateNoWindow = True
            P.StartInfo.RedirectStandardOutput = True
            P.StartInfo.RedirectStandardError = True
            AddHandler P.OutputDataReceived, Sub(s, e) OnLine(e.Data)
            AddHandler P.ErrorDataReceived, Sub(s, e) OnLine(e.Data)
            P.Start()
            P.BeginOutputReadLine()
            P.BeginErrorReadLine()
            While Not P.WaitForExit(300)
                If CancellationToken.IsCancellationRequested Then
                    Try
                        P.Kill()
                    Catch
                    End Try
                    Throw New System.OperationCanceledException()
                End If
            End While
            If P.ExitCode <> 0 Then
                Dim Detail As String = ""
                SyncLock Tail
                    Dim LastLines = Tail.Where(Function(l) l.Length > 0).ToList()
                    If LastLines.Count > 6 Then LastLines = LastLines.Skip(LastLines.Count - 6).ToList()
                    Detail = String.Join(vbCrLf, LastLines)
                End SyncLock
                Throw New Exception($"BlueMap 渲染失败（退出码 {P.ExitCode}）" & If(Detail = "", "", "：" & vbCrLf & Detail))
            End If
        End Using
    End Sub

    Private Sub HandleLine(Line As String, OnProgress As Action(Of String))
        If String.IsNullOrWhiteSpace(Line) Then Return
        Logger.Info("[BlueMap] " & Line)
        If OnProgress Is Nothing Then Return
        If Line.Contains("updating map") Then
            
            Dim PercentMark As Integer = Line.LastIndexOf("%"c)
            If PercentMark > 0 Then
                Dim Start As Integer = PercentMark - 1
                While Start >= 0 AndAlso (Char.IsDigit(Line(Start)) OrElse Line(Start) = "."c)
                    Start -= 1
                End While
                Dim Text As String = Line.Substring(Start + 1, PercentMark - Start - 1).Trim("."c)
                If Text <> "" Then OnProgress($"正在渲染 3D 地图… {Text}%")
            End If
        ElseIf Line.Contains("Loading resources") Then
            OnProgress("正在加载材质与模型…")
        ElseIf Line.Contains("Downloading") Then
            OnProgress("正在下载 Minecraft 客户端资源…")
        End If
    End Sub

    Private Function IsJavaAtLeast21(JavaExe As String) As Boolean
        Try
            Dim Psi As New ProcessStartInfo(JavaExe, "-version") With {
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True}
            Using P As Process = Process.Start(Psi)
                Dim Text As String = P.StandardError.ReadToEnd() & P.StandardOutput.ReadToEnd()
                P.WaitForExit(5000)
                Dim M As Match = Regex.Match(Text, "version ""(?:1\.)?(\d+)")
                If M.Success Then Return CInt(M.Groups(1).Value) >= 21
            End Using
        Catch
        End Try
        Return True
    End Function

    
    
    
    Public Function StartServer(Info As ModSave.SaveInfo, JavaExe As String) As String
        Dim Root As String = GetRoot(Info)
        StopServer(Info.Path)
        CleanStaleServers()
        Dim Port As Integer = GetFreePort()
        DirectoryUtils.Create(Root & "config\")
        FileUtils.Write(Root & "config\webserver.conf",
            "enabled: true" & vbCrLf &
            "webroot: ""web""" & vbCrLf &
            $"port: {Port}" & vbCrLf)

        Dim P As New Process()
        P.StartInfo.FileName = JavaExe
        P.StartInfo.Arguments = $"-jar ""{EnsureAsciiJarPath()}"" -c ""{ToJavaPath(Root & "config")}"" -w"
        P.StartInfo.WorkingDirectory = ToJavaPath(Root)
        P.StartInfo.UseShellExecute = False
        P.StartInfo.CreateNoWindow = True
        P.StartInfo.RedirectStandardOutput = True
        P.StartInfo.RedirectStandardError = True
        AddHandler P.OutputDataReceived, Sub(s, e) If Not String.IsNullOrEmpty(e.Data) Then Logger.Info("[BlueMap] " & e.Data)
        AddHandler P.ErrorDataReceived, Sub(s, e) If Not String.IsNullOrEmpty(e.Data) Then Logger.Info("[BlueMap] " & e.Data)
        P.Start()
        P.BeginOutputReadLine()
        P.BeginErrorReadLine()
        ServerProcesses(Info.Path) = P
        RegisterCleanup()

        Dim Deadline As DateTime = Now.AddSeconds(25)
        While Now < Deadline
            If P.HasExited Then Throw New Exception($"BlueMap 网页服务器启动失败（退出码 {P.ExitCode}）")
            Try
                Using Client As New TcpClient()
                    Client.Connect(IPAddress.Loopback, Port)
                    Logger.Info($"BlueMap 网页服务器已启动：http://127.0.0.1:{Port}/")
                    Return $"http://127.0.0.1:{Port}/"
                End Using
            Catch
                Threading.Thread.Sleep(200)
            End Try
        End While
        Throw New Exception("BlueMap 网页服务器启动超时")
    End Function

    Public Sub StopServer(SavePath As String)
        Dim P As Process = Nothing
        If ServerProcesses.TryGetValue(SavePath, P) Then
            Try
                If Not P.HasExited Then
                    P.Kill()
                    P.WaitForExit(3000)
                End If
            Catch
            End Try
            ServerProcesses.Remove(SavePath)
        End If
    End Sub

    
    
    
    Public Sub CleanStaleServers()
        Try
            Using Searcher As New ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'java.exe'")
                For Each Obj As ManagementObject In Searcher.Get()
                    Dim Cmd As String = TryCast(Obj("CommandLine"), String)
                    If String.IsNullOrEmpty(Cmd) Then Continue For
                    If Not Cmd.Contains("bluemap-") Then Continue For
                    If Not (Cmd.Contains("PCL\Cache\BlueMap") OrElse Cmd.Contains("BlueMapLinks")) Then Continue For
                    Dim TargetId As Integer = Convert.ToInt32(Obj("ProcessId"))
                    If ServerProcesses.Values.Any(Function(P) P.Id = TargetId) Then Continue For
                    Try
                        Process.GetProcessById(TargetId).Kill()
                        Logger.Info($"已清理残留的 BlueMap 服务进程：{TargetId}")
                    Catch
                    End Try
                Next
            End Using
        Catch ex As Exception
            Logger.Warn(ex, "清理残留 BlueMap 进程失败")
        End Try
    End Sub

    Public Sub StopAllServers()
        For Each P In ServerProcesses.Values
            Try
                If Not P.HasExited Then
                    P.Kill()
                    P.WaitForExit(3000)
                End If
            Catch
            End Try
        Next
        ServerProcesses.Clear()
    End Sub

    Private Sub RegisterCleanup()
        If CleanupRegistered Then Return
        CleanupRegistered = True
        AddHandler AppDomain.CurrentDomain.ProcessExit, Sub() StopAllServers()
    End Sub

    Private Function GetFreePort() As Integer
        Dim Listener As New TcpListener(IPAddress.Loopback, 0)
        Listener.Start()
        Dim Port As Integer = DirectCast(Listener.LocalEndpoint, IPEndPoint).Port
        Listener.Stop()
        Return Port
    End Function

End Module
