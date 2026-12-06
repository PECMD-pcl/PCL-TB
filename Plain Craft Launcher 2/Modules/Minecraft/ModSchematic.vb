Imports System.Text

''' <summary>
''' 【PCL TB】投影原理图（Litematica / MCEdit Schematic / 原版结构）读取模块。
''' 从 PCL FE/CE 的 NBT 预览逻辑抽出，自包含轻量 NBT 解析器，只读元数据不读方块数据。
''' </summary>
Public Module ModSchematic

    Public Class SchematicInfo
        Public Property Name As String = ""
        Public Property Author As String = ""
        Public Property Description As String = ""
        Public Property SizeText As String = ""
        Public Property RegionCount As String = ""
        Public Property TotalBlocks As String = ""
        Public Property TotalVolume As String = ""
        Public Property FileSize As String = ""
    End Class

    Private Class StopRead
        Inherits Exception
    End Class

    ''' <summary>读取投影文件元数据；失败时抛异常。</summary>
    Public Function ReadInfo(FileName As String) As SchematicInfo
        Dim Result As New SchematicInfo
        Try
            Result.FileSize = FormatSize(New IO.FileInfo(FileName).Length)
        Catch
        End Try
        Using Reader As New NbtReader(FileName)
            Try
                Reader.ReadRoot()
            Catch ex As StopRead
            End Try
            Dim V = Reader.Info
            Result.Name = V.FirstValue("Metadata/Name")
            Result.Author = V.FirstValue("Metadata/Author")
            Result.Description = V.FirstValue("Metadata/Description")
            Result.RegionCount = V.FirstValue("Metadata/RegionCount")
            Result.TotalBlocks = V.FirstValue("Metadata/TotalBlocks")
            Result.TotalVolume = V.FirstValue("Metadata/TotalVolume")

            If V.Regions.Count > 0 Then
                Dim R = V.Regions(0)
                Dim X = V.FirstValue($"Regions/{R}/Size/x")
                Dim Y = V.FirstValue($"Regions/{R}/Size/y")
                Dim Z = V.FirstValue($"Regions/{R}/Size/z")
                If X <> "" AndAlso Y <> "" AndAlso Z <> "" Then Result.SizeText = $"{AbsNum(X)} × {AbsNum(Y)} × {AbsNum(Z)}"
            End If
            If Result.SizeText = "" Then Result.SizeText = V.FirstValue("size")
            If Result.SizeText = "" Then
                Dim W = V.FirstValue("Width", "Schematic/Width")
                Dim H = V.FirstValue("Height", "Schematic/Height")
                Dim L = V.FirstValue("Length", "Schematic/Length")
                If W <> "" AndAlso H <> "" AndAlso L <> "" Then Result.SizeText = $"{AbsNum(W)} × {AbsNum(H)} × {AbsNum(L)}"
            End If
        End Using
        Return Result
    End Function

    Public Function FormatSize(Size As Long) As String
        If Size >= 1073741824L Then Return $"{Math.Round(Size / 1073741824.0, 1)} GB"
        If Size >= 1048576L Then Return $"{Math.Round(Size / 1048576.0, 1)} MB"
        If Size >= 1024L Then Return $"{Math.Round(Size / 1024.0, 0)} KB"
        Return $"{Size} B"
    End Function

    Private Function AbsNum(Text As String) As String
        Try
            Return Math.Abs(CLng(Text)).ToString()
        Catch
            Return Text
        End Try
    End Function

    Private Class NbtData
        Public ReadOnly Values As New Dictionary(Of String, String)
        Public ReadOnly Regions As New List(Of String)
        Public Sub SetValue(Path As String, Value As String)
            Values(Path) = Value
        End Sub
        Public Function FirstValue(ParamArray Paths() As String) As String
            For Each Path As String In Paths
                If Values.ContainsKey(Path) Then Return Values(Path)
            Next
            Return ""
        End Function
    End Class

    Private Class NbtReader
        Implements IDisposable
        Private ReadOnly Strm As IO.Stream
        Public ReadOnly Info As New NbtData

        Public Sub New(FileName As String)
            Dim Raw As IO.Stream = IO.File.OpenRead(FileName)
            Dim Head(1) As Byte
            Dim N As Integer = Raw.Read(Head, 0, 2)
            Raw.Position = 0
            If N = 2 AndAlso Head(0) = &H1F AndAlso Head(1) = &H8B Then
                Strm = New IO.Compression.GZipStream(Raw, IO.Compression.CompressionMode.Decompress)
            Else
                Strm = Raw
            End If
        End Sub

        Public Sub ReadRoot()
            If ReadByte() <> 10 Then Throw New IO.InvalidDataException("不是有效的 NBT 文件")
            ReadString()
            ReadCompound("")
        End Sub

        Private Sub ReadCompound(Path As String)
            Do
                Dim TagType As Byte = ReadByte()
                If TagType = 0 Then Exit Do
                Dim TagName As String = ReadString()
                Dim ChildPath As String = If(Path = "", TagName, Path & "/" & TagName)
                Select Case TagType
                    Case 1, 2, 3, 4
                        Info.SetValue(ChildPath, ReadNumber(If(TagType = 1, 1, If(TagType = 2, 2, If(TagType = 3, 4, 8)))).ToString())
                    Case 5, 6
                        Skip(TagType, 0)
                    Case 7
                        SkipBytes(ReadNumber(4))
                    Case 8
                        Dim Value As String = ReadString()
                        Info.SetValue(ChildPath, Value)
                        If (Path = "" OrElse Path = "Schematic") AndAlso TagName = "Length" Then Throw New StopRead()
                    Case 9
                        Dim ItemType As Byte = ReadByte()
                        Dim Count As Long = ReadNumber(4)
                        If Count < 0 OrElse Count > 100000000L Then Throw New IO.InvalidDataException("NBT 列表长度异常")
                        If Path = "" AndAlso TagName = "size" AndAlso ItemType = 3 AndAlso Count >= 3 Then
                            Info.SetValue(ChildPath, $"{ReadNumber(4)} × {ReadNumber(4)} × {ReadNumber(4)}")
                            If Count = 3 Then Throw New StopRead()
                            For i As Long = 4 To Count
                                Skip(ItemType, 1)
                            Next
                        Else
                            For i As Long = 1 To Count
                                Skip(ItemType, 1)
                            Next
                        End If
                    Case 10
                        If Path = "Regions" Then
                            Info.Regions.Add(TagName)
                            ReadCompound(ChildPath)
                            Throw New StopRead()
                        Else
                            ReadCompound(ChildPath)
                        End If
                    Case 11
                        SkipBytes(ReadNumber(4) * 4)
                    Case 12
                        SkipBytes(ReadNumber(4) * 8)
                    Case Else
                        Throw New IO.InvalidDataException($"未知的 NBT 标签类型 {TagType}")
                End Select
            Loop
        End Sub

        Private Function ReadByte() As Byte
            Return ReadBytes(1)(0)
        End Function

        Private Function ReadNumber(Size As Integer) As Long
            Dim Buf As Byte() = ReadBytes(Size)
            Dim V As Long = 0
            For i As Integer = 0 To Size - 1
                V = (V << 8) Or Buf(i)
            Next
            If Size = 2 AndAlso V >= 32768L Then V -= 65536L
            If Size = 4 AndAlso V >= 2147483648L Then V -= 4294967296L
            Return V
        End Function

        Private Function ReadString() As String
            Dim Len As Integer = CInt(ReadNumber(2))
            If Len < 0 OrElse Len > 1048576 Then Throw New IO.InvalidDataException("NBT 字符串长度异常")
            If Len = 0 Then Return ""
            Return Encoding.UTF8.GetString(ReadBytes(Len))
        End Function

        Private Function ReadBytes(Count As Integer) As Byte()
            Dim Buf(Count - 1) As Byte
            Dim Done As Integer = 0
            While Done < Count
                Dim N As Integer = Strm.Read(Buf, Done, Count - Done)
                If N <= 0 Then Throw New IO.EndOfStreamException()
                Done += N
            End While
            Return Buf
        End Function

        Private Sub SkipBytes(Count As Long)
            If Count <= 0 Then Return
            Const Chunk As Integer = 4096
            Dim Buf(Chunk - 1) As Byte
            While Count > 0
                Dim Want As Integer = CInt(Math.Min(Count, Chunk))
                Dim Done As Integer = 0
                While Done < Want
                    Dim N As Integer = Strm.Read(Buf, Done, Want - Done)
                    If N <= 0 Then Throw New IO.EndOfStreamException()
                    Done += N
                End While
                Count -= Want
            End While
        End Sub

        Private Sub Skip(TagType As Byte, Depth As Integer)
            If Depth > 256 Then Throw New IO.InvalidDataException("NBT 嵌套层级过深")
            Select Case TagType
                Case 1, 2, 3, 4
                    ReadNumber(If(TagType = 1, 1, If(TagType = 2, 2, If(TagType = 3, 4, 8))))
                Case 5
                    ReadBytes(4)
                Case 6
                    ReadBytes(8)
                Case 7
                    SkipBytes(ReadNumber(4))
                Case 8
                    ReadString()
                Case 9
                    Dim ItemType As Byte = ReadByte()
                    Dim Count As Long = ReadNumber(4)
                    If Count < 0 OrElse Count > 100000000L Then Throw New IO.InvalidDataException("NBT 列表长度异常")
                    For i As Long = 1 To Count
                        Skip(ItemType, Depth + 1)
                    Next
                Case 10
                    Do
                        Dim ChildType As Byte = ReadByte()
                        If ChildType = 0 Then Exit Do
                        ReadString()
                        Skip(ChildType, Depth + 1)
                    Loop
                Case 11
                    SkipBytes(ReadNumber(4) * 4)
                Case 12
                    SkipBytes(ReadNumber(4) * 8)
                Case Else
                    Throw New IO.InvalidDataException($"未知的 NBT 标签类型 {TagType}")
            End Select
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            Strm.Dispose()
        End Sub
    End Class

End Module
