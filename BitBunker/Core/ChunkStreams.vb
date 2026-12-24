Option Strict On
Option Explicit On

Imports System.Buffers.Binary
Imports System.IO
Imports System.Security.Cryptography
Imports System.Threading

' The two one-way streams behind a .vault file: 1 MB pieces, each sealed with AES-256-GCM.

Friend Module ChunkFormat
    Friend Const ChunkSize As Integer = 1024 * 1024
    Friend Const TagSize As Integer = 16

    ''' <summary>Piece number + "last piece" mark: catches pieces that were moved, removed or cut off.</summary>
    Friend Function MakeNonce(index As Long, isLast As Boolean) As Byte()
        Dim nonce(11) As Byte
        BinaryPrimitives.WriteInt64LittleEndian(nonce, index)
        nonce(11) = If(isLast, CByte(1), CByte(0))
        Return nonce
    End Function
End Module

Friend MustInherit Class OneWayStream
    Inherits Stream
    Public Overrides ReadOnly Property CanRead As Boolean = False
    Public Overrides ReadOnly Property CanWrite As Boolean = False
    Public Overrides ReadOnly Property CanSeek As Boolean = False
    Public Overrides ReadOnly Property Length As Long
        Get
            Throw New NotSupportedException()
        End Get
    End Property
    Public Overrides Property Position As Long
        Get
            Throw New NotSupportedException()
        End Get
        Set(value As Long)
            Throw New NotSupportedException()
        End Set
    End Property
    Public Overrides Sub Flush()
    End Sub
    Public Overrides Function Seek(offset As Long, origin As SeekOrigin) As Long
        Throw New NotSupportedException()
    End Function
    Public Overrides Sub SetLength(value As Long)
        Throw New NotSupportedException()
    End Sub
    Public Overrides Function Read(buffer As Byte(), offset As Integer, count As Integer) As Integer
        Throw New NotSupportedException()
    End Function
    Public Overrides Sub Write(buffer As Byte(), offset As Integer, count As Integer)
        Throw New NotSupportedException()
    End Sub
End Class

Friend NotInheritable Class EncryptStream
    Inherits OneWayStream

    Private ReadOnly _output As Stream, _aes As AesGcm, _header As Byte()
    Private ReadOnly _progress As IProgress(Of Long), _token As CancellationToken
    Private ReadOnly _chunk(ChunkFormat.ChunkSize - 1) As Byte
    Private _used As Integer, _index As Long, _total As Long

    Public Sub New(output As Stream, aes As AesGcm, header As Byte(), progress As IProgress(Of Long), token As CancellationToken)
        _output = output : _aes = aes : _header = header : _progress = progress : _token = token
    End Sub

    Public Overrides ReadOnly Property CanWrite As Boolean = True

    Public Overrides Sub Write(buffer As Byte(), offset As Integer, count As Integer)
        While count > 0
            If _used = _chunk.Length Then WriteChunk(isLast:=False)
            Dim n = Math.Min(count, _chunk.Length - _used)
            Array.Copy(buffer, offset, _chunk, _used, n)
            _used += n : offset += n : count -= n
        End While
    End Sub

    ''' <summary>Writes the last piece. Without it the file counts as cut short.</summary>
    Public Sub Finish()
        WriteChunk(isLast:=True)
        CryptographicOperations.ZeroMemory(_chunk)
    End Sub

    Private Sub WriteChunk(isLast As Boolean)
        _token.ThrowIfCancellationRequested()
        Dim plain = _chunk.AsSpan(0, _used).ToArray()
        Dim cipher(_used - 1) As Byte, tag(ChunkFormat.TagSize - 1) As Byte, size(3) As Byte
        _aes.Encrypt(ChunkFormat.MakeNonce(_index, isLast), plain, cipher, tag, _header)
        CryptographicOperations.ZeroMemory(plain)
        BinaryPrimitives.WriteInt32LittleEndian(size, _used)
        _output.Write(size, 0, size.Length)
        _output.Write(tag, 0, tag.Length)
        _output.Write(cipher, 0, cipher.Length)
        _index += 1 : _total += _used : _used = 0
        _progress?.Report(_total)
    End Sub
End Class

Friend NotInheritable Class DecryptStream
    Inherits OneWayStream

    Private ReadOnly _input As Stream, _aes As AesGcm, _header As Byte()
    Private ReadOnly _progress As IProgress(Of Long), _token As CancellationToken
    Private _plain As Byte() = Array.Empty(Of Byte)()
    Private _pos As Integer, _index As Long, _total As Long, _done As Boolean

    Public Sub New(input As Stream, aes As AesGcm, header As Byte(), progress As IProgress(Of Long), token As CancellationToken)
        _input = input : _aes = aes : _header = header : _progress = progress : _token = token
    End Sub

    Public Overrides ReadOnly Property CanRead As Boolean = True

    Public Overrides Function Read(buffer As Byte(), offset As Integer, count As Integer) As Integer
        If count = 0 Then Return 0
        While _pos = _plain.Length
            If _done Then Return 0
            ReadChunk()
        End While
        Dim n = Math.Min(count, _plain.Length - _pos)
        Array.Copy(_plain, _pos, buffer, offset, n)
        _pos += n
        Return n
    End Function

    ''' <summary>True when the locked folder was empty.</summary>
    Public Function IsEmpty() As Boolean
        If _index = 0 Then ReadChunk()
        Return _done AndAlso _total = 0
    End Function

    Private Sub ReadChunk()
        _token.ThrowIfCancellationRequested()
        Dim head(3 + ChunkFormat.TagSize) As Byte
        If _input.ReadAtLeast(head, head.Length, throwOnEndOfStream:=False) < head.Length Then Throw Damaged()
        Dim size = BinaryPrimitives.ReadInt32LittleEndian(head)
        If size < 0 OrElse size > ChunkFormat.ChunkSize Then Throw Damaged()
        Dim cipher(size - 1) As Byte, plain(size - 1) As Byte
        If _input.ReadAtLeast(cipher, size, throwOnEndOfStream:=False) < size Then Throw Damaged()

        Dim isLast = _input.Position = _input.Length
        Try
            _aes.Decrypt(ChunkFormat.MakeNonce(_index, isLast), cipher, head.AsSpan(4).ToArray(), plain, _header)
        Catch ex As AuthenticationTagMismatchException
            If _index = 0 Then Throw New CryptographicException(Tr("Wrong password, or the file is damaged."), ex)
            Throw Damaged()
        End Try
        CryptographicOperations.ZeroMemory(_plain)
        _plain = plain : _pos = 0 : _index += 1 : _done = isLast : _total += size
        _progress?.Report(_total)
    End Sub

    Private Shared Function Damaged() As Exception
        Return New CryptographicException(Tr("The file is damaged or incomplete."))
    End Function
End Class
