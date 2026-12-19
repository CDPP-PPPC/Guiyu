using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
namespace Harbor;
internal static class CopyProof
{
    private const int BufferSize = 81920;
    public static string Write(Stream source, FileStream destination, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (!source.CanRead || !destination.CanWrite) throw new ArgumentException("无法读取源文件或写入临时文件。");
        source.Seek(0, SeekOrigin.Begin);
        destination.Seek(0, SeekOrigin.Begin);
        if(destination.Length!=0)throw new IOException("临时文件非空");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[BufferSize];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, read);
            hash.AppendData(buffer, 0, read);
        }
        destination.Flush(true);
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    public static string Digest(Stream input, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.CanRead) throw new ArgumentException("无法读取校验文件。");
        input.Seek(0, SeekOrigin.Begin);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[BufferSize];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
