Imports System.Net
Imports System.Net.Sockets
Imports Newtonsoft.Json.Linq

''' <summary>
''' Minecraft 服务器列表探测（Server List Ping，1.7+ 协议）。
''' 对齐 PCL CE 2.15.1 的 McPingService 核心流程：handshake(0x00) + status(0x00) + pong(0x01)。
''' </summary>
Public Module ModMcPing

    ''' <summary>服务器探测结果。</summary>
    Public Class Result
        Public Property Success As Boolean = False
        Public Property Motd As String = ""
        Public Property PlayersOnline As Integer = 0
        Public Property PlayersMax As Integer = 0
        Public Property Latency As Long = 0
        Public Property VersionName As String = ""
        Public Property Favicon As Byte() = Nothing
        Public Property ErrorMessage As String = ""
    End Class

    ''' <summary>协议版本号（1.20.4），仅用于握手，服务端以此决定响应格式；多数服务器不严格校验。</summary>
    Private Const ProtocolVersion As Integer = 765

    ''' <summary>探测服务器（同步，超时 6 秒）。</summary>
    Public Function Ping(Address As String, Optional Port As Integer = 25565) As Result
        Dim R As New Result()
        Try
            '解析地址（支持 ip 或域名）
            Dim Ip As IPAddress = Nothing
            If IPAddress.TryParse(Address, Ip) Then
                'IP 直接用
                Else
                    '域名解析：加超时保护（DNS 无响应时会卡很久）
                    Dim DnsTask = Task.Run(Function() Dns.GetHostAddresses(Address))
                    If Not DnsTask.Wait(5000) Then
                        R.ErrorMessage = "域名解析超时"
                        Return R
                    End If
                    Dim HostEntry = DnsTask.Result
                If HostEntry Is Nothing OrElse HostEntry.Length = 0 Then
                    R.ErrorMessage = "域名解析失败"
                    Return R
                End If
                Ip = HostEntry(0)
            End If

            Using Client As New TcpClient()
                '带超时的连接
                Dim ConnectTask = Client.ConnectAsync(Ip, Port)
                If Not ConnectTask.Wait(6000) Then
                    R.ErrorMessage = "连接超时"
                    Return R
                End If
                Client.SendTimeout = 6000
                Client.ReceiveTimeout = 6000
                Using Stream As NetworkStream = Client.GetStream()
                    'NetworkStream 不尊重 Socket.ReceiveTimeout，必须显式设置读写超时
                    Stream.ReadTimeout = 6000
                    Stream.WriteTimeout = 6000
                    '1) handshake: 包长度 + 包ID(0x00) + 协议版本 + 地址 + 端口 + 下一状态(1=status)
                    Dim Handshake As New List(Of Byte)
                    Handshake.AddRange(EncodeVarInt(0)) '包ID 0x00（握手包，必须有！缺了会导致服务器拒收报"超出流末尾"）
                    Handshake.AddRange(EncodeVarInt(ProtocolVersion))
                    Dim HostBytes = Text.Encoding.UTF8.GetBytes(Address)
                    Handshake.AddRange(EncodeVarInt(HostBytes.Length))
                    Handshake.AddRange(HostBytes)
                    Handshake.AddRange(BitConverter.GetBytes(CUShort(Port)).Reverse())
                    Handshake.AddRange(EncodeVarInt(1)) 'state=1 (status)
                    Handshake.InsertRange(0, EncodeVarInt(Handshake.Count))
                    Stream.Write(Handshake.ToArray(), 0, Handshake.Count)

                    '2) status request: length=1, packet id=0
                    Stream.Write({1, 0}, 0, 2)

                    '3) ping request: length=9, id=1, 8字节时间戳
                    Dim PingPkt As New List(Of Byte) From {9, 1}
                    Dim Ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    PingPkt.AddRange(BitConverter.GetBytes(Ts).Reverse())
                    Stream.Write(PingPkt.ToArray(), 0, PingPkt.Count)

                    '4) 读响应：读到 status JSON 即返回；pong 包可选（部分服务器不返回）
                    Dim JsonBytes As Byte() = Nothing
                    Dim Sw = Diagnostics.Stopwatch.StartNew()
                    Do While JsonBytes Is Nothing
                        Dim PacketLen = ReadVarInt(Stream)
                        If PacketLen <= 0 OrElse PacketLen > 1048576 Then
                            R.ErrorMessage = "响应包异常"
                            Return R
                        End If
                        Dim Data = ReadExact(Stream, PacketLen)
                        Using Ms As New IO.MemoryStream(Data)
                            Dim PacketId = ReadVarInt(Ms)
                            If PacketId = 0 Then
                                Dim JsonLen = ReadVarInt(Ms)
                                JsonBytes = ReadExact(Ms, JsonLen)
                            ElseIf PacketId = 1 Then
                                'pong：忽略，延迟用 Stopwatch
                            End If
                        End Using
                    Loop
                    Sw.Stop()
                    Dim PingMs As Long = Sw.ElapsedMilliseconds

                    '解析 JSON
                    If JsonBytes IsNot Nothing Then
                        Dim Json = Text.Encoding.UTF8.GetString(JsonBytes)
                        Dim Obj = JObject.Parse(Json)
                        R.Motd = ParseMotd(Obj("description"))
                        Dim Players = Obj("players")
                        If Players IsNot Nothing Then
                            R.PlayersOnline = If(Players("online")?.Value(Of Integer), 0)
                            R.PlayersMax = If(Players("max")?.Value(Of Integer), 0)
                        End If
                        Dim Ver = Obj("version")
                        If Ver IsNot Nothing Then R.VersionName = If(Ver("name")?.ToString, "")
                        '服务器图标（data:image/png;base64,...）
                        Dim Fv = Obj("favicon")?.ToString()
                        If Not String.IsNullOrEmpty(Fv) AndAlso Fv.StartsWith("data:image/png;base64,") Then
                            Try
                                R.Favicon = Convert.FromBase64String(Fv.Substring("data:image/png;base64,".Length))
                            Catch : End Try
                        End If
                    End If
                    R.Latency = PingMs
                    R.Success = True
                End Using
            End Using
        Catch ex As Exception
            R.ErrorMessage = ex.Message
            Logger.Warn(ex, $"[McPing] 探测 {Address}:{Port} 失败")
        End Try
        Return R
    End Function

    ''' <summary>把 description（字符串或带 extra 的对象）转成纯文本 MOTD。</summary>
    Private Function ParseMotd(Node As JToken) As String
        If Node Is Nothing Then Return ""
        If TypeOf Node Is JValue Then Return Node.ToString()
        If TypeOf Node Is JObject Then
            Dim Obj = DirectCast(Node, JObject)
            Dim BaseText = If(Obj("text")?.ToString, "")
            Dim Extra = Obj("extra")
            If Extra IsNot Nothing AndAlso TypeOf Extra Is JArray Then
                Dim Sb As New Text.StringBuilder(BaseText)
                For Each Item In DirectCast(Extra, JArray)
                    Sb.Append(ParseMotd(Item))
                Next
                Return Sb.ToString()
            End If
            Return BaseText
        End If
        Return Node.ToString()
    End Function

    ''' <summary>编码 VarInt（MC 协议变长整数）。</summary>
    Private Function EncodeVarInt(Value As Integer) As Byte()
        Dim Result As New List(Of Byte)
        Dim V As UInteger = CUInt(Value)
        Do
            Dim B As Byte = CByte(V And &H7FUI)
            V >>= 7
            If V <> 0 Then B = CByte(B Or &H80UI)
            Result.Add(B)
        Loop While V <> 0
        Return Result.ToArray()
    End Function

    ''' <summary>从流读 VarInt。</summary>
    Private Function ReadVarInt(Stream As IO.Stream) As Integer
        Dim Value As Integer = 0
        Dim Shift As Integer = 0
        For i = 1 To 5
            Dim B = Stream.ReadByte()
            If B < 0 Then Throw New IO.EndOfStreamException()
            Value = Value Or ((B And &H7F) << Shift)
            If (B And &H80) = 0 Then Return Value
            Shift += 7
        Next
        Throw New IO.InvalidDataException("VarInt 过长")
    End Function

    Private Function ReadExact(Stream As IO.Stream, Count As Integer) As Byte()
        Dim Buf(Count - 1) As Byte
        Dim Read As Integer = 0
        While Read < Count
            Dim N = Stream.Read(Buf, Read, Count - Read)
            If N <= 0 Then Throw New IO.EndOfStreamException()
            Read += N
        End While
        Return Buf
    End Function

End Module
