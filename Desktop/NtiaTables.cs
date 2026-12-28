using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace BandForecast;

// This reader is deliberately specific to NTIA's 080121 distribution.
// Never run the legacy installer or extract an archive-provided path.
internal static class NtiaTables
{
    internal static bool Enabled =>
#if NTIA_SETUP
        true;
#else
        false;
#endif
    internal const string Source="https://its.ntia.gov/media/38663/itshfbc_080121.zip";
    internal const string Terms="https://its.ntia.gov/software/high-frequency/windows-32-bit-hf-propagation-models/";
    const int ArchiveSize=4526923;
    const string ArchiveHash="DCE8CB3204B264472C2CD25C7332D8273EC3DE7601098F561A46EFEF1B0941CC";
    static readonly (string Name,string Hash)[] Tables=LocalInstallation.Files
        .Where(f=>f.Name.StartsWith("coeffs/",StringComparison.Ordinal)).ToArray();

    static void Require(bool ok)
    {
        if(!ok)throw new InvalidDataException("Unexpected NTIA data.");
    }

    static bool Matches(byte[] bytes,string hash)=>
        Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash,StringComparison.OrdinalIgnoreCase);

    internal static bool Ready(string directory)
    {
        try
        {
            return Tables.Length==13 && Tables.All(t=>{
                var file=new FileInfo(Path.Combine(directory,t.Name));
                return file.Exists && file.Length<=94848 && Matches(File.ReadAllBytes(file.FullName),t.Hash);
            });
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
    }

    internal static async Task Download(string directory,CancellationToken token)
    {
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
        await Fetch(client,directory,token);
    }

    internal static async Task Fetch(HttpClient client,string directory,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(Ready(directory))return;
        using var response=await client.GetAsync(Source,HttpCompletionOption.ResponseHeadersRead,token);
        if(response.StatusCode!=System.Net.HttpStatusCode.OK)throw new HttpRequestException("NTIA download unavailable.");
        Require(response.Content.Headers.ContentLength is null or ArchiveSize);
        await using var stream=await response.Content.ReadAsStreamAsync(token);
        var zip=new byte[ArchiveSize];
        await stream.ReadExactlyAsync(zip,token);
        Require(await stream.ReadAsync(new byte[1],token)==0);
        await Task.Run(()=>Install(zip,directory,token),token);
    }

    static byte[] ReadExact(Stream stream,int size)
    {
        var data=new byte[size];
        stream.ReadExactly(data);
        Require(stream.ReadByte()==-1);
        return data;
    }

    static byte[] Normalize(ReadOnlySpan<byte> data)
    {
        if(data.Length==94848)return data.ToArray();
        Require(data.Length==38570);
        using var bytes=new MemoryStream(38552);
        foreach(int n in new[]{240,11184,5328,3528,3168,1920,7128,4400,1584})
        {
            Require(data[0]==255 && data[n+9]==255 &&
                BinaryPrimitives.ReadInt32LittleEndian(data[1..])==n &&
                BinaryPrimitives.ReadInt32LittleEndian(data[(n+5)..])==n);
            bytes.Write(data.Slice(1,n+8));
            data=data[(n+10)..];
        }
        Require(data.IsEmpty);
        return bytes.ToArray();
    }

    internal static void Install(byte[] zip,string directory,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Require(zip.Length==ArchiveSize && Matches(zip,ArchiveHash));
        using var archive=new ZipArchive(new MemoryStream(zip,false));
        Require(archive.Entries.Count==1 && archive.Entries[0].FullName=="itshfbc_080121.exe");
        using var entry=archive.Entries[0].Open();
        var payload=ReadExact(entry,4577997);
        Require(payload.AsSpan(72704,8).SequenceEqual("tiz1\x01\0\0\0"u8));
        using var z=new ZLibStream(new MemoryStream(payload,72712,payload.Length-72712,false),CompressionMode.Decompress);
        var files=ReadExact(z,12358978);
        var wanted=Tables.ToDictionary(t=>@"0011\F7\"+Path.GetFileName(t.Name).ToUpperInvariant());
        var verified=new Dictionary<string,byte[]>();
        int count=0;
        for(int i=0;i<files.Length;count++)
        {
            token.ThrowIfCancellationRequested();
            var header=files.AsSpan(i,40);
            Require(header[..4].SequenceEqual("tzff"u8));
            int size=BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
            int len=BinaryPrimitives.ReadUInt16LittleEndian(header[38..]);
            var name=Encoding.Latin1.GetString(files,i+40,len);
            int start=i+40+len;
            if(wanted.Remove(name,out var table))
            {
                var normalized=Normalize(files.AsSpan(start,size));
                Require(Matches(normalized,table.Hash));
                verified.Add(table.Name,normalized);
            }
            i=checked(start+size);
        }
        Require(count==390 && wanted.Count==0 && verified.Count==13);
        // Write to a sibling directory so an interrupted transfer cannot become active.
        var staging=directory+".partial-"+Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Path.Combine(staging,"coeffs"));
            foreach(var (name,data) in verified)File.WriteAllBytes(Path.Combine(staging,name),data);
            Require(Ready(staging));
            token.ThrowIfCancellationRequested();
            if(Ready(directory))return;
            if(Directory.Exists(directory))Directory.Move(directory,directory+".invalid-"+Guid.NewGuid().ToString("N"));
            Directory.Move(staging,directory);
        }
        finally
        {
            if(Directory.Exists(staging))Directory.Delete(staging,true);
        }
    }
}
