// Offline regression checks against the published assembly. No network requests.
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.IO.Compression;
var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
var type=assembly.GetType("BandForecast.NtiaTables")!;
var flags=BindingFlags.NonPublic|BindingFlags.Static;
var fetch=type.GetMethod("Fetch",flags)!;
var ready=type.GetMethod("Ready",flags)!;
var root=Directory.CreateTempSubdirectory("ntia-check-").FullName;
var target=Path.Combine(root,"cache");
var archive=File.ReadAllBytes(args[1]);
var handler=new TestSource();
using var client=new HttpClient(handler);
bool Ready()=>(bool)ready.Invoke(null,[target])!;
Task Fetch(CancellationToken token=default)=>(Task)fetch.Invoke(null,[client,target,token])!;
void Check(bool ok,string msg){if(!ok)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
async Task Reject(string msg,byte[] data,HttpStatusCode status=HttpStatusCode.OK)
{
    handler.Reply=()=>new(status){Content=new ByteArrayContent(data)};
    try{await Fetch();throw new Exception("Accepted "+msg);}
    catch(Exception e) when(e is InvalidDataException or HttpRequestException or EndOfStreamException){}
    Check(!Directory.Exists(target),msg);
}
try
{
    Check(!Ready() && handler.Count==0,"empty cache stays offline");
    await Reject("redirect rejected",[],HttpStatusCode.Redirect);
    await Reject("unavailable server",[],HttpStatusCode.ServiceUnavailable);
    await Reject("truncation rejected",archive[..^1]);
    await Reject("oversize rejected",[..archive,1]);
    var altered=archive.ToArray();altered[^50]^=1;
    await Reject("modified bytes rejected",altered);
    handler.Reply=()=>throw new HttpRequestException("offline");
    try{await Fetch();throw new Exception("unexpected success");}catch(HttpRequestException){}
    Check(!Ready(),"offline leaves no partial data");
    int before=handler.Count;
    try{await Fetch(new CancellationToken(true));throw new Exception("accepted cancellation");}catch(OperationCanceledException){}
    Check(handler.Count==before && !Ready(),"cancel before request");
    handler.Reply=()=>new(HttpStatusCode.OK){Content=new ByteArrayContent(archive)};
    await Fetch();
    var files=Directory.GetFiles(target,"*",SearchOption.AllDirectories);
    Check(Ready() && files.Length==13 && files.Sum(f=>new FileInfo(f).Length)==557472,"exact 13 pinned tables only");
    before=handler.Count;
    await Fetch();
    Check(handler.Count==before,"offline reuse with no request");
    File.WriteAllText(files[0],"bad");
    Check(!Ready(),"corrupt local data rejected");
    await Fetch();
    Check(Ready() && handler.Count==before+1,"repair with explicit retry");
    using var zip=ZipFile.OpenRead(args[2]);
    var hashes=files.Select(f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))).ToHashSet();
    foreach(var item in zip.Entries)
    {
        if(item.FullName.StartsWith("model/data/") || item.Name.StartsWith("itshfbc_") ||
           item.Name.EndsWith(".daw") || item.Name.EndsWith(".bin"))throw new Exception(item.FullName);
        using var s=item.Open();
        if(hashes.Contains(Convert.ToHexString(SHA256.HashData(s)))) throw new Exception("Table in ZIP");
    }
    Check(zip.GetEntry("model/voacapl.exe")!=null && zip.GetEntry("model/NOTICE-NTIA.txt")!=null,"engine and notice present, no standalone tables or installer");
}
finally{Directory.Delete(root,true);}
class TestSource:HttpMessageHandler
{
    internal int Count;
    internal Func<HttpResponseMessage> Reply=()=>throw new Exception("unexpected network");
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        Count++;
        if(request.Method!=HttpMethod.Get || request.RequestUri?.AbsoluteUri!="https://its.ntia.gov/media/38663/itshfbc_080121.zip" ||
            request.Content!=null || request.Headers.Any())throw new Exception("unexpected request fields");
        return Task.FromResult(Reply());
    }
}
