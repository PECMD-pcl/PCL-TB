Imports System.IO
Imports System.IO.Compression
Imports System.Text

''' <summary>
''' 精简 NBT 解析器：只读取 level.dat（gzip 压缩 NBT）里存档页需要的几个字段。
''' 避免引入 fNbt 第三方库，对齐 PCL CE 的 SaveManager 读取能力（只读，不写）。
''' </summary>
Public Module ModLevelNbt

    ''' <summary>从 level.dat 读出的存档信息。</summary>
    Public Class LevelInfo
        Public Property Success As Boolean = False
        Public Property LevelName As String = ""
        Public Property LastPlayed As Long = 0
        Public Property DataVersion As Integer = 0
        Public Property GameType As Integer = 0
        Public Property Difficulty As Integer = 0
        Public Property Hardcore As Boolean = False
        Public Property Seed As Long = 0
        Public Property ErrorMessage As String = ""
    End Class

    ''' <summary>NBT 标签类型编号。</summary>
    Private Enum TagType As Byte
        [End] = 0
        [Byte] = 1
        [Short] = 2
        [Int] = 3
        [Long] = 4
        [Single] = 5
        [Double] = 6
        ByteArray = 7
        [String] = 8
        List = 9
        Compound = 10
        IntArray = 11
        LongArray = 12
    End Enum

    ''' <summary>读取 level.dat，返回世界信息。</summary>
    Public Function ReadLevelDat(LevelDatPath As String) As LevelInfo
        Dim R As New LevelInfo()
        Try
            If Not File.Exists(LevelDatPath) Then
                R.ErrorMessage = "level.dat 不存在"
                Return R
            End If
            Using Fs As New FileStream(LevelDatPath, FileMode.Open, FileAccess.Read)
                '检测 gzip 头（1F 8B），决定是否需要解压
                Dim B0 = Fs.ReadByte()
                Dim B1 = Fs.ReadByte()
                Fs.Position = 0
                Using Stream As Stream = If(B0 = &H1F AndAlso B1 = &H8B, DirectCast(New GZipStream(Fs, CompressionMode.Decompress), Stream), Fs)
                    Dim Reader As New NbtReader(Stream)
                    'NBT 根格式：[tag类型=10][根名称(String)][根 Compound 内容]
                    '必须先跳过根 tag 和名称，否则会把 tag 字节 10 当成子字段类型导致解析错位
                    Reader.SkipRootHeader()
                    '根的第一个字段通常是 "Data" (Compound)；
                    '部分版本/存档可能没有 Data 键，此时直接用根（不能用 Root("Data") 否则抛 KeyNotFound）
                    Dim Root = Reader.ReadCompound()
                    Dim Data As Object = If(Root.ContainsKey("Data"), Root("Data"), DirectCast(Root, Object))
                    If TypeOf Data Is Dictionary(Of String, Object) Then
                        Dim D = DirectCast(Data, Dictionary(Of String, Object))
                        R.LevelName = GetStr(D, "LevelName")
                        R.LastPlayed = GetLong(D, "LastPlayed")
                        R.DataVersion = GetInt(D, "DataVersion")
                        R.GameType = GetInt(D, "GameType")
                        R.Difficulty = GetInt(D, "Difficulty")
                        R.Seed = GetLong(D, "RandomSeed")
                        '1.26+ 的 difficulty 在 Data.Difficulty.Difficulty 子 compound
                        If R.Difficulty = 0 AndAlso D.ContainsKey("Difficulty") AndAlso TypeOf D("Difficulty") Is Dictionary(Of String, Object) Then
                            R.Difficulty = GetInt(DirectCast(D("Difficulty"), Dictionary(Of String, Object)), "Difficulty")
                        End If
                        R.Hardcore = GetByte(D, "hardcore") <> 0
                        R.Success = True
                    Else
                        R.ErrorMessage = "level.dat 格式异常"
                    End If
                End Using
            End Using
        Catch ex As Exception
            R.ErrorMessage = ex.Message
            Logger.Warn(ex, $"[NBT] 读取 {LevelDatPath} 失败")
        End Try
        Return R
    End Function

    Private Function GetStr(D As Dictionary(Of String, Object), Key As String) As String
        If D.ContainsKey(Key) AndAlso TypeOf D(Key) Is String Then Return DirectCast(D(Key), String)
        Return ""
    End Function
    Private Function GetInt(D As Dictionary(Of String, Object), Key As String) As Integer
        If D.ContainsKey(Key) Then
            If TypeOf D(Key) Is Integer Then Return DirectCast(D(Key), Integer)
            If TypeOf D(Key) Is Short Then Return DirectCast(D(Key), Short)
            If TypeOf D(Key) Is Byte Then Return DirectCast(D(Key), Byte)
        End If
        Return 0
    End Function
    Private Function GetLong(D As Dictionary(Of String, Object), Key As String) As Long
        If D.ContainsKey(Key) Then
            If TypeOf D(Key) Is Long Then Return DirectCast(D(Key), Long)
            If TypeOf D(Key) Is Integer Then Return CLng(D(Key))
        End If
        Return 0
    End Function
    Private Function GetByte(D As Dictionary(Of String, Object), Key As String) As Byte
        If D.ContainsKey(Key) AndAlso TypeOf D(Key) Is Byte Then Return DirectCast(D(Key), Byte)
        Return 0
    End Function

    ''' <summary>NBT 二进制读取器（大端序）。</summary>
    Private Class NbtReader
        Private ReadOnly S As Stream

        Public Sub New(Stream As Stream)
            Me.S = Stream
        End Sub

        Private Function ReadByte() As Byte
            Dim B = S.ReadByte()
            If B < 0 Then Throw New EndOfStreamException()
            Return CByte(B)
        End Function

        Private Function ReadBytes(Count As Integer) As Byte()
            Dim Buf(Count - 1) As Byte
            Dim Read As Integer = 0
            While Read < Count
                Dim N = S.Read(Buf, Read, Count - Read)
                If N <= 0 Then Throw New EndOfStreamException()
                Read += N
            End While
            Return Buf
        End Function

        Private Function ReadUShort() As UShort
            Dim B = ReadBytes(2)
            Return CUShort((B(0) << 8) Or B(1))
        End Function

        Private Function ReadInt() As Integer
            Dim B = ReadBytes(4)
            Return (B(0) << 24) Or (B(1) << 16) Or (B(2) << 8) Or B(3)
        End Function

        Private Function ReadLong() As Long
            Dim B = ReadBytes(8)
            Dim Hi As Long = 0
            For i = 0 To 3 : Hi = (Hi << 8) Or B(i) : Next
            Dim Lo As Long = 0
            For i = 4 To 7 : Lo = (Lo << 8) Or B(i) : Next
            Return (Hi << 32) Or (Lo And &HFFFFFFFFL)
        End Function

        Private Function ReadString() As String
            Dim Len = ReadUShort()
            If Len = 0 Then Return ""
            Return Encoding.UTF8.GetString(ReadBytes(Len))
        End Function

        ''' <summary>跳过 NBT 根节点的 tag 类型和名称，定位到根 Compound 内容起点。</summary>
        Public Sub SkipRootHeader()
            Dim RootType = ReadByte()
            If RootType <> TagType.Compound Then Throw New InvalidDataException($"NBT 根类型不是 Compound：{RootType}")
            ReadString() '根名称（通常为空字符串）
        End Sub

        ''' <summary>读取一个 Compound（不含类型ID和名称，调用方已读）。</summary>
        Public Function ReadCompound() As Dictionary(Of String, Object)
            Dim Result As New Dictionary(Of String, Object)()
            Do
                Dim TypeId = ReadByte()
                If TypeId = TagType.End Then Exit Do
                Dim Name = ReadString()
                Result(Name) = ReadPayload(DirectCast(TypeId, TagType))
            Loop
            Return Result
        End Function

        Private Function ReadPayload(T As TagType) As Object
            Select Case T
                Case TagType.Byte : Return ReadByte()
                Case TagType.Short : Return CShort(ReadUShort())
                Case TagType.Int : Return ReadInt()
                Case TagType.Long : Return ReadLong()
                Case TagType.Single
                    Dim B = ReadBytes(4)
                    Return BitConverter.ToSingle(New Byte() {B(3), B(2), B(1), B(0)}, 0)
                Case TagType.Double
                    Dim B = ReadBytes(8)
                    Dim Rev = New Byte(7) {}
                    For i = 0 To 7 : Rev(i) = B(7 - i) : Next
                    Return BitConverter.ToDouble(Rev, 0)
                Case TagType.String : Return ReadString()
                Case TagType.ByteArray
                    Dim Len = ReadInt()
                    Return ReadBytes(Len)
                Case TagType.IntArray
                    Dim Len = ReadInt()
                    Dim Arr(Len - 1) As Integer
                    For i = 0 To Len - 1 : Arr(i) = ReadInt() : Next
                    Return Arr
                Case TagType.LongArray
                    Dim Len = ReadInt()
                    Dim Arr(Len - 1) As Long
                    For i = 0 To Len - 1 : Arr(i) = ReadLong() : Next
                    Return Arr
                Case TagType.List
                    Dim ItemType = ReadByte()
                    Dim Len = ReadInt()
                    Dim L As New List(Of Object)()
                    For i = 1 To Len
                        L.Add(ReadPayload(DirectCast(ItemType, TagType)))
                    Next
                    Return L
                Case TagType.Compound
                    Return ReadCompound()
                Case Else
                    Throw New InvalidDataException($"未知 NBT 类型：{T}")
            End Select
        End Function
    End Class

End Module
