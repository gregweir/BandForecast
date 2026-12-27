using System.Security.Cryptography;
using System.Text.Json;

namespace BandForecast;

// Only filenames and digests. No model code, input tables or runtime data.
internal sealed record LocalInstallation(string ProgramPath,string DataPath,string Digest)
{
    internal static string FileName=>OperatingSystem.IsWindows()?"voacapl.exe":"voacapl";
    internal static bool Supported=>!Voacap.PracticeOnly && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux());
    internal static readonly (string Name,string Hash)[] Files=[
        ("antennas/default/isotrope","b18cbf626853802c332d81db5a97c1121b7b091d9004d430289ce569ed926f27"),
        ("coeffs/coeff01w.bin","ac032273a96d3c6d70b9df85162d8b59519a8b2a653349062509b68ce51067fc"),
        ("coeffs/coeff02w.bin","c9fc358e9870299fc2ab7f1bc5151c15f0f2e98e94a7e1895abba67d48059a57"),
        ("coeffs/coeff03w.bin","1993d8d6fd42cefba4cd5d2bb6a7c5df28f29551b0cbb4dd8002d0e5ff023070"),
        ("coeffs/coeff04w.bin","c65322e7302a7b52015233ea05e39c88f0e6efddade679a25926d3b8609710d3"),
        ("coeffs/coeff05w.bin","165d025bcd7345de6b954c3eeacb5aa5aadffcf02105b4dbbb15ba64f992818f"),
        ("coeffs/coeff06w.bin","5f8b6439b5e0db94437817da06895cbe45cefa346461d4b9d3db8a9749d9aa85"),
        ("coeffs/coeff07w.bin","5b69867018897ed9be26ec48615174cfd0c76dc8927d5ebc868273537a7b0da3"),
        ("coeffs/coeff08w.bin","104ea8c5707f281afceec169d08bf4b804fdbbba8b2b44cdae1b63a350ec2e60"),
        ("coeffs/coeff09w.bin","97ea78f802896bd033c0b563c11cc550b304c498a8689d351e824e5033db9801"),
        ("coeffs/coeff10w.bin","7a7557c1c8100c2842c8c30dd83844d80ea958cf4cd080ccbbe56eadbfb91abc"),
        ("coeffs/coeff11w.bin","144e0e4fbdeff474ce1feb65fffebe48b639435c99db939421814a1c9a4354ab"),
        ("coeffs/coeff12w.bin","b78e44b1b13c557f7f43d48d48a24a13a6f05388a81647890857ff632d1e4d7c"),
        ("coeffs/fof2CCIR.daw","bd78d04018c07996b0427b2da60b5a95471f74c832862fed93ebddee10437f7f"),
        ("database/north_pole.txt","fc66cfdefc506142c44afca9225de1adb3c89c3f67e5047d82dc6ff5137333e6"),
        ("database/version.w32","9bbeb3cd59663c52c0a74a8043480455255e875dcf639893db8b40447136a01f"),
    ];

    private static void Local(string path)
    {
        if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            (OperatingSystem.IsWindows() && (path.StartsWith(@"\\") || path.StartsWith("//") ||
             new DriveInfo(Path.GetPathRoot(path)!).DriveType==DriveType.Network)))
            throw new InvalidDataException("Choose a local installation on this computer.");
    }

    internal const string LogXZip="https://github.com/sauveteur71/LogX_AI/archive/refs/tags/v1.2-beta12.zip";
    internal const string LogXDigest="C47A23DB496B2A16791F3A991911C9839FAE219B91071F2D060A773976E6B6D8";

    internal static LocalInstallation InspectLogX(string folder)
    {
        Local(folder);
        const string release="LogX_AI-1.2-beta12";
        var inside=Path.Combine("concours","voacap","win64");
        // Explorer's Extract All normally adds one outer folder. Never scan Downloads.
        foreach(var relative in new[]{"",inside,Path.Combine(release,inside)})
        {
            var dir=Path.Combine(folder,relative);
            var exe=Path.Combine(dir,"voacapl.exe");
            var data=Path.Combine(dir,"itshfbc");
            if(!File.Exists(exe) || !Directory.Exists(data))continue;
            var candidate=Inspect(exe,data);
            if(candidate.Digest!=LogXDigest)throw new InvalidDataException("Unexpected LogX_AI program.");
            return candidate;
        }
        throw new DirectoryNotFoundException();
    }

    internal static string? FindData(string program)
    {
        Local(program);
        var folder=Path.GetDirectoryName(program)!;
        var parent=Path.GetDirectoryName(folder)??folder;
        return new[]{Path.Combine(folder,"data"),Path.Combine(folder,"itshfbc"),folder,
            Path.Combine(parent,"itshfbc"),Path.Combine(parent,"share","voacapl","itshfbc"),
            Path.Combine(parent,"share","itshfbc"),Path.Combine(parent,"data"),parent,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"itshfbc")}
            .FirstOrDefault(dir=>File.Exists(Path.Combine(dir,"coeffs","coeff01w.bin")));
    }

    internal void CheckPaths()
    {
        if(!Supported)throw new PlatformNotSupportedException();
        Local(ProgramPath);
        Local(DataPath);
        if(!Path.GetFileName(ProgramPath).Equals(FileName,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)
           || Digest is not {Length:64} || !Digest.All(Uri.IsHexDigit))
            throw new InvalidDataException("Choose the VOACAPL program.");
    }

    internal static LocalInstallation Inspect(string program,string data)
    {
        var candidate=new LocalInstallation(program,data,new string('0',64));
        candidate.CheckPaths();
        using var stream=File.OpenRead(program);
        if(stream.Length is <4 or >128_000_000 || (OperatingSystem.IsWindows()
            ? stream.ReadByte()!='M' || stream.ReadByte()!='Z'
            : stream.ReadByte()!=127 || stream.ReadByte()!='E' || stream.ReadByte()!='L' || stream.ReadByte()!='F'))
            throw new InvalidDataException("Choose a native VOACAPL program for this computer.");
        stream.Position=0;
        return candidate with {Digest=Convert.ToHexString(SHA256.HashData(stream))};
    }

    internal static LocalInstallation? Load(string path)
    {
        if(!Supported || !File.Exists(path))return null;
        try
        {
            var install=JsonSerializer.Deserialize<LocalInstallation>(File.ReadAllBytes(path));
            install?.CheckPaths();
            return install;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
