Option Strict On
Option Explicit On

Imports System.Buffers.Binary
Imports System.IO
Imports System.IO.Compression
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading

''' <summary>There is nothing hidden here, or the password is wrong. On purpose nobody can tell which.</summary>
Public Class NothingHiddenException
    Inherits CryptographicException
    Public Sub New()
        MyBase.New(Tr("Either nothing is hidden here, or the password is wrong."))
    End Sub
End Class

''' <summary>A long row of small numbers whose lowest bit may be changed: colour values or sound samples.</summary>
Public MustInherit Class Slots
    Public MustOverride ReadOnly Property Count As Long
    ' always asked for in rising order
    Public MustOverride Function [Get](index As Long) As Byte
    Public MustOverride Sub [Set](index As Long, value As Byte)
End Class

Public NotInheritable Class ArraySlots
    Inherits Slots
    Private ReadOnly _data As Byte()
    Public Sub New(data As Byte())
        _data = data
    End Sub
    Public Overrides ReadOnly Property Count As Long
        Get
            Return _data.Length
        End Get
    End Property
    Public Overrides Function [Get](index As Long) As Byte
        Return _data(CInt(index))
    End Function
    Public Overrides Sub [Set](index As Long, value As Byte)
        _data(CInt(index)) = value
    End Sub
End Class

''' <summary>The first byte of every group of size_ bytes in a file, through a small window: a whole film's sound does not fit in memory.</summary>
Public NotInheritable Class FileSlots
    Inherits Slots
    Implements IDisposable
    Private ReadOnly _file As FileStream
    Private ReadOnly _size As Integer
    Private ReadOnly _window((1 << 20) - 1) As Byte
    Private _start As Long = -1
    Private _filled As Integer
    Private _changed As Boolean
    Public Sub New(path_ As String, size_ As Integer, writing As Boolean)
        _file = New FileStream(path_, FileMode.Open, If(writing, FileAccess.ReadWrite, FileAccess.Read), FileShare.None, 1)
        _size = size_
    End Sub
    Public Overrides ReadOnly Property Count As Long
        Get
            Return _file.Length \ _size
        End Get
    End Property
    Private Function Place(index As Long) As Integer
        Dim at = index * _size
        If _start < 0 OrElse at < _start OrElse at >= _start + _filled Then
            Save()
            _start = (at \ _window.Length) * _window.Length
            _file.Position = _start
            _filled = _file.ReadAtLeast(_window, _window.Length, throwOnEndOfStream:=False)
        End If
        Return CInt(at - _start)
    End Function
    Private Sub Save()
        If Not _changed Then Return
        _file.Position = _start
        _file.Write(_window, 0, _filled)
        _changed = False
    End Sub
    Public Overrides Function [Get](index As Long) As Byte
        Return _window(Place(index))
    End Function
    Public Overrides Sub [Set](index As Long, value As Byte)
        _window(Place(index)) = value
        _changed = True
    End Sub
    Public Sub Dispose() Implements IDisposable.Dispose
        Try
            Save()
        Finally
            _file.Dispose()
        End Try
    End Sub
End Class

''' <summary>
''' Hides an encrypted .vault in the pixels of a picture, in the samples of a sound, or behind the end of any file.
''' Both start from 40 bytes that look random: salt (16) | length (8, masked) | check (16). The rest is masked too, so
''' no recognisable mark is left. Inside, every bit goes to the lowest bit of one colour value or sample, at a place that
''' only the password gives, spread evenly over the whole picture or sound.
''' </summary>
Public Module Stego

    Public Const HeadSize As Integer = 40
    Private Const HeadBits As Integer = HeadSize * 8

    ''' <summary>AES in counter mode: an endless stream of random-looking bytes from a key.</summary>
    Private NotInheritable Class KeyStream
        Implements IDisposable
        Private ReadOnly _aes As Aes = Aes.Create()
        Private ReadOnly _counters(65535) As Byte
        Private _bytes As Byte() = Array.Empty(Of Byte)()
        Private _pos As Integer
        Private _counter As Long

        Public Sub New(key As Byte())
            _aes.Key = key
        End Sub

        Private Sub Refill()
            For i = 0 To _counters.Length - 1 Step 16
                BinaryPrimitives.WriteInt64LittleEndian(_counters.AsSpan(i), _counter)
                _counter += 1
            Next
            _bytes = _aes.EncryptEcb(_counters, PaddingMode.None)
            _pos = 0
        End Sub

        Public Sub Mask(data As Byte(), count As Integer)
            For i = 0 To count - 1
                If _pos = _bytes.Length Then Refill()
                data(i) = data(i) Xor _bytes(_pos)
                _pos += 1
            Next
        End Sub

        Public Function NextUInt32() As UInteger
            If _pos = _bytes.Length Then Refill()
            Dim value = BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(_pos))
            _pos += 4
            Return value
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            _aes.Dispose()
        End Sub
    End Class

    Private NotInheritable Class Keys
        Implements IDisposable
        Public ReadOnly Head As Byte()
        Public ReadOnly Check As Byte()
        Public ReadOnly Body As KeyStream
        Public ReadOnly Places As KeyStream
        Public Sub New(password As String, salt As Byte())
            Dim main = Passwords.DeriveKey(password, salt, Passwords.Iterations)
            Head = Part(main, "hide head") : Check = Part(main, "hide check")
            Body = New KeyStream(Part(main, "hide body")) : Places = New KeyStream(Part(main, "hide places"))
            CryptographicOperations.ZeroMemory(main)
        End Sub
        Private Shared Function Part(main As Byte(), name As String) As Byte()
            Return HKDF.DeriveKey(HashAlgorithmName.SHA256, main, 32, Encoding.ASCII.GetBytes(name))
        End Function
        Public Sub Dispose() Implements IDisposable.Dispose
            Body.Dispose() : Places.Dispose()
        End Sub
    End Class

    Private Function MakeHead(salt As Byte(), length As Long, keys_ As Keys) As Byte()
        Dim head(HeadSize - 1) As Byte, size(7) As Byte
        salt.CopyTo(head, 0)
        BinaryPrimitives.WriteInt64LittleEndian(size, length)
        Using mask As New KeyStream(keys_.Head)
            mask.Mask(size, 8)
        End Using
        size.CopyTo(head, 16)
        HMACSHA256.HashData(keys_.Check, head.AsSpan(0, 24).ToArray()).AsSpan(0, 16).CopyTo(head.AsSpan(24))
        Return head
    End Function

    ''' <summary>The length, or -1 when this is not ours or the password is wrong.</summary>
    Private Function ReadHead(head As Byte(), keys_ As Keys) As Long
        Dim good = HMACSHA256.HashData(keys_.Check, head.AsSpan(0, 24).ToArray())
        If Not CryptographicOperations.FixedTimeEquals(good.AsSpan(0, 16), head.AsSpan(24, 16)) Then Return -1
        Dim size = head.AsSpan(16, 8).ToArray()
        Using mask As New KeyStream(keys_.Head)
            mask.Mask(size, 8)
        End Using
        Return BinaryPrimitives.ReadInt64LittleEndian(size)
    End Function

    ' ---------- in the pixels ----------

    ''' <summary>How many bytes fit into a picture.</summary>
    Public Function Capacity(width As Integer, height As Integer) As Long
        Return Math.Max(0L, (CLng(width) * height * 3 - HeadBits) \ 8)
    End Function

    ''' <summary>Changes the samples (3 per pixel) so that they hold the payload.</summary>
    Public Sub HideInSamples(samples As Byte(), payload As Byte(), password As String, Optional token As CancellationToken = Nothing)
        HideInSlots(New ArraySlots(samples), payload, password, token)
    End Sub

    Public Sub HideInSlots(samples As Slots, payload As Byte(), password As String, Optional token As CancellationToken = Nothing)
        Dim room = samples.Count - HeadBits, bits = CLng(payload.Length) * 8
        If room < bits OrElse bits = 0 Then Throw New InvalidDataException(Tr("The files do not fit inside this file."))
        Dim salt = RandomNumberGenerator.GetBytes(16)
        Using keys_ As New Keys(password, salt)
            Dim head = MakeHead(salt, payload.Length, keys_)
            Dim body = CType(payload.Clone(), Byte())
            keys_.Body.Mask(body, body.Length)
            Dim direction = RandomNumberGenerator.GetBytes(HeadSize + body.Length)
            For i = 0 To HeadBits - 1
                SetBit(samples, i, (head(i \ 8) >> (i And 7)) And 1, (direction(i \ 8) >> (i And 7)) And 1)
            Next
            Dim from = 0L
            For i = 0L To bits - 1
                If (i And &HFFFFF) = 0 Then token.ThrowIfCancellationRequested()
                Dim until_ = (i + 1) * room \ bits
                Dim at = HeadBits + from + ((CLng(keys_.Places.NextUInt32()) * (until_ - from)) >> 32)
                Dim b = CInt(i \ 8), s = CInt(i And 7)
                SetBit(samples, at, (body(b) >> s) And 1, (direction(HeadSize + b) >> s) And 1)
                from = until_
            Next
        End Using
    End Sub

    ''' <summary>One up or one down at random when the bit is not right already: less visible to analysis than always overwriting.</summary>
    Private Sub SetBit(samples As Slots, at As Long, bit As Integer, up As Integer)
        Dim v = CInt(samples.Get(at))
        If (v And 1) = bit Then Return
        If v = 0 Then
            v = 1
        ElseIf v = 255 Then
            v = 254
        Else
            v += If(up = 1, 1, -1)
        End If
        samples.Set(at, CByte(v))
    End Sub

    Public Function RevealFromSamples(samples As Byte(), password As String, Optional token As CancellationToken = Nothing) As Byte()
        Return RevealFromSlots(New ArraySlots(samples), password, token)
    End Function

    Public Function RevealFromSlots(samples As Slots, password As String, Optional token As CancellationToken = Nothing) As Byte()
        If samples.Count <= HeadBits Then Throw New NothingHiddenException()
        Dim head(HeadSize - 1) As Byte
        For i = 0 To HeadBits - 1
            If (samples.Get(i) And 1) = 1 Then head(i \ 8) = head(i \ 8) Or CByte(1 << (i And 7))
        Next
        Using keys_ As New Keys(password, head.AsSpan(0, 16).ToArray())
            Dim length = ReadHead(head, keys_), room = samples.Count - HeadBits
            If length <= 0 OrElse length > room \ 8 Then Throw New NothingHiddenException()
            Dim body(CInt(length) - 1) As Byte, bits = length * 8, from = 0L
            For i = 0L To bits - 1
                If (i And &HFFFFF) = 0 Then token.ThrowIfCancellationRequested()
                Dim until_ = (i + 1) * room \ bits
                Dim at = HeadBits + from + ((CLng(keys_.Places.NextUInt32()) * (until_ - from)) >> 32)
                If (samples.Get(at) And 1) = 1 Then body(CInt(i \ 8)) = body(CInt(i \ 8)) Or CByte(1 << CInt(i And 7))
                from = until_
            Next
            keys_.Body.Mask(body, body.Length)
            Return body
        End Using
    End Function

    ' ---------- behind the end of a file ----------
    ' cover | masked payload | the 40 bytes. Players and viewers stop at the end of the real picture or film.

    Public Sub HideBehind(cover As String, payload As String, output As String, password As String,
                          Optional progress As IProgress(Of Long) = Nothing, Optional token As CancellationToken = Nothing)
        Dim salt = RandomNumberGenerator.GetBytes(16)
        Using keys_ As New Keys(password, salt), target As New FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16),
              a As New FileStream(cover, FileMode.Open, FileAccess.Read, FileShare.Read, 1), b As New FileStream(payload, FileMode.Open, FileAccess.Read, FileShare.Read, 1)
            Dim done = 0L
            Copy(a, target, a.Length, Nothing, progress, token, done)
            Copy(b, target, b.Length, keys_.Body, progress, token, done)
            Dim head = MakeHead(salt, b.Length, keys_)
            target.Write(head, 0, head.Length)
            target.Flush(True)
        End Using
    End Sub

    ''' <summary>False when nothing of ours is at the end of the file (or the password is wrong).</summary>
    Public Function TryRevealBehind(file_ As String, output As String, password As String,
                                    Optional progress As IProgress(Of Long) = Nothing, Optional token As CancellationToken = Nothing) As Boolean
        Using source As New FileStream(file_, FileMode.Open, FileAccess.Read, FileShare.Read, 1)
            If source.Length <= HeadSize Then Return False
            Dim head(HeadSize - 1) As Byte
            source.Position = source.Length - HeadSize
            source.ReadExactly(head, 0, HeadSize)
            Using keys_ As New Keys(password, head.AsSpan(0, 16).ToArray())
                Dim length = ReadHead(head, keys_)
                If length <= 0 OrElse length > source.Length - HeadSize Then Return False
                source.Position = source.Length - HeadSize - length
                Using target As New FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16)
                    Dim done = 0L
                    Copy(source, target, length, keys_.Body, progress, token, done)
                End Using
                Return True
            End Using
        End Using
    End Function

    Private Sub Copy(source As Stream, target As Stream, count As Long, mask As KeyStream, progress As IProgress(Of Long), token As CancellationToken, ByRef done As Long)
        Dim buffer((1 << 20) - 1) As Byte
        While count > 0
            token.ThrowIfCancellationRequested()
            Dim n = CInt(Math.Min(count, buffer.Length))
            source.ReadExactly(buffer, 0, n)
            mask?.Mask(buffer, n)
            target.Write(buffer, 0, n)
            count -= n
            done += n
            progress?.Report(done)
        End While
    End Sub

    ' ---------- PNG ----------

    ''' <summary>Writes a plain 24-bit PNG (samples in the order red, green, blue) without colour notes that a viewer could apply.</summary>
    Public Sub WritePng(target As Stream, width As Integer, height As Integer, samples As Byte())
        target.Write({137, 80, 78, 71, 13, 10, 26, 10}, 0, 8)
        Dim head(12) As Byte
        BinaryPrimitives.WriteInt32BigEndian(head, width)
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height)
        head(8) = 8
        head(9) = 2
        WriteChunk(target, "IHDR", head, head.Length)
        Dim stride = width * 3
        Using packed As New MemoryStream()
            Using z As New ZLibStream(packed, CompressionLevel.Optimal, leaveOpen:=True)
                Dim line(stride) As Byte
                For y = 0 To height - 1
                    Dim at = y * stride
                    ' filter 1 (difference to the pixel on the left) on the first line, 4 (Paeth) on the others
                    line(0) = CByte(If(y = 0, 1, 4))
                    For x = 0 To stride - 1
                        Dim a = If(x >= 3, CInt(samples(at + x - 3)), 0), guess = a
                        If y > 0 Then
                            Dim b = CInt(samples(at + x - stride)), c = If(x >= 3, CInt(samples(at + x - stride - 3)), 0)
                            Dim pa = Math.Abs(b - c), pb = Math.Abs(a - c), pc = Math.Abs(a + b - 2 * c)
                            guess = If(pa <= pb AndAlso pa <= pc, a, If(pb <= pc, b, c))
                        End If
                        line(x + 1) = CByte((CInt(samples(at + x)) - guess) And 255)
                    Next
                    z.Write(line, 0, line.Length)
                Next
            End Using
            Dim all = packed.GetBuffer(), sent = 0, total = CInt(packed.Length), part((1 << 20) - 1) As Byte
            While sent < total
                Dim n = Math.Min(part.Length, total - sent)
                Buffer.BlockCopy(all, sent, part, 0, n)
                WriteChunk(target, "IDAT", part, n)
                sent += n
            End While
        End Using
        WriteChunk(target, "IEND", Array.Empty(Of Byte)(), 0)
    End Sub

    Private ReadOnly CrcTable As UInteger() = MakeCrcTable()
    Private Function MakeCrcTable() As UInteger()
        Dim t(255) As UInteger
        For i = 0 To 255
            Dim c = CUInt(i)
            For k = 0 To 7
                c = If((c And 1UI) = 1UI, &HEDB88320UI Xor (c >> 1), c >> 1)
            Next
            t(i) = c
        Next
        Return t
    End Function

    Private Sub WriteChunk(target As Stream, type As String, data As Byte(), count As Integer)
        Dim n(3) As Byte, name = Encoding.ASCII.GetBytes(type), crc = &HFFFFFFFFUI
        BinaryPrimitives.WriteInt32BigEndian(n, count)
        target.Write(n, 0, 4)
        target.Write(name, 0, 4)
        target.Write(data, 0, count)
        For Each b In name
            crc = CrcTable(CInt((crc Xor b) And 255UI)) Xor (crc >> 8)
        Next
        For i = 0 To count - 1
            crc = CrcTable(CInt((crc Xor data(i)) And 255UI)) Xor (crc >> 8)
        Next
        BinaryPrimitives.WriteUInt32BigEndian(n, Not crc)
        target.Write(n, 0, 4)
    End Sub
End Module
