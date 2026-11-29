using System;
using System.IO;
using System.Linq;
using System.Threading;
using HmkParts;
class TestParts
{
    static readonly Work work = new Work(CancellationToken.None, null);
    static void Need(bool yes, string message){ if (!yes) throw new Exception(message); }
    static void Reject(Action run){try {run();} catch {return;} throw new Exception("Unexpected success");}
    static void Equal(string path, byte[] data){Need(File.ReadAllBytes(path).SequenceEqual(data),path);}
    static void CopyAll(string src,string dst) {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f,Path.Combine(dst,Path.GetFileName(f)),true);
    }
    static byte[] RandomFile(int size){var data=new byte[size];new Random(2026).NextBytes(data);return data;}
    public static void Main(string[] args)
    {
        string root=Path.Combine(Path.GetTempPath(),"hmk-parts-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string prefix="Dữ liệu", source=Path.Combine(root,"Kiếm khách.zip");
        string pieces=Path.Combine(root,"parts"), initial=Path.Combine(root,"first"), received=Path.Combine(root,"received");
        string manifest=Storage.Current(pieces,prefix), receiveManifest=Storage.Current(received,prefix);
        string joined=Path.Combine(root,"khôi phục.zip");
        byte[] data=RandomFile(28000011); File.WriteAllBytes(source,data);
        var one=Storage.Split(source,pieces,prefix,1000000,false,work);
        Need(one.parts.All(p=>p.bytes>0&&p.bytes<=1000000),"cap");
        Need(Storage.Export(manifest,initial,false,work)==one.parts.Count,"first send");
        CopyAll(initial,received); Storage.Join(receiveManifest,joined,false,work); Equal(joined,data);
        var times = Directory.GetFiles(pieces,"*.part").ToDictionary(p=>p,File.GetLastWriteTimeUtc);
        Storage.Split(source,pieces,prefix,1000000,false,work);
        Need(times.All(p=>File.GetLastWriteTimeUtc(p.Key)==p.Value),"wrote identical piece");
        int at = 5100000; data[at]^=123; File.WriteAllBytes(source,data);
        Storage.Split(source,pieces,prefix,1000000,false,work);
        string delta=Path.Combine(root,"delta");
        int change=Storage.Export(manifest,delta,false,work);
        Need(change==1,"expected one new piece, got "+change);
        CopyAll(delta,received); Storage.Join(receiveManifest,joined,true,work); Equal(joined,data);
        var updated = new byte[data.Length+85];
        Buffer.BlockCopy(data,0,updated,0,at);
        Buffer.BlockCopy(data,at,updated,at+85,data.Length-at);
        File.WriteAllBytes(source,updated);
        var three=Storage.Split(source,pieces,prefix,1000000,false,work);
        string delta2=Path.Combine(root,"insert");
        int inserted=Storage.Export(manifest,delta2,false,work);
        Need(inserted>0 && inserted<5,"insertion propagated: "+inserted);
        CopyAll(delta2,received);Storage.Join(receiveManifest,joined,true,work);Equal(joined,updated);
        Need(Storage.Export(manifest,Path.Combine(root,"complete"),true,work)==three.parts.Count,"full send from updated set");
        Reject(()=>Storage.Export(manifest,delta,false,work)); Reject(()=>Storage.Export(manifest,pieces,true,work));
        string missing=Path.Combine(received,three.parts[0].file);
        byte[] saved=File.ReadAllBytes(missing); File.Delete(missing);
        File.WriteAllText(joined,"working destination");
        Reject(()=>Storage.Join(receiveManifest,joined,true,work));
        Need(File.ReadAllText(joined)=="working destination","failed join overwrote destination");
        saved[0]^=1; File.WriteAllBytes(missing,saved);
        Reject(()=>Storage.Join(receiveManifest,joined,true,work)); Need(File.ReadAllText(joined)=="working destination","corrupt overwrite");
        string corrupt=Path.Combine(pieces,three.parts[0].file); File.WriteAllBytes(corrupt,saved);
        Storage.Split(source,pieces,prefix,1000000,false,work); Storage.Join(manifest,joined,true,work); Equal(joined,updated);
        string bad=Path.Combine(root,"tampered.json");
        string json=File.ReadAllText(manifest); File.WriteAllText(bad,json.Replace(three.parts[0].file,"../outside.part"));
        Reject(()=>Storage.Join(bad,joined,true,work)); Reject(()=>Storage.Join(manifest,manifest,true,work));
        Reject(()=>Storage.Split(source,pieces,"../bad",1000000,true,work));
        Reject(()=>Storage.Split(source,pieces,"NUL",1000000,true,work));
        byte[] snapshot=File.ReadAllBytes(manifest);
        using(var cancel=new CancellationTokenSource()) {
            var cancelWork=new Work(cancel.Token,(done,length)=>cancel.Cancel());
            Reject(()=>Storage.Split(source,pieces,prefix,1000000,true,cancelWork));
            Equal(manifest,snapshot); Reject(()=>Storage.Join(manifest,joined,true,cancelWork));
            Equal(joined,updated);
        }
        Need(!Directory.GetFiles(pieces,"*.tmp").Any() && !Directory.GetFiles(pieces,"*.lock").Any(),"left temp/lock");
        string fixedFolder=Path.Combine(root,"fixed"), shortFile=Path.Combine(root,"fixed.bin");
        var fixedData=new byte[2000003]; fixedData[2000002]=15; File.WriteAllBytes(shortFile,fixedData);
        var four=Storage.Split(shortFile,fixedFolder,"Test",1000000,true,work);
        Need(four.parts.Select(p=>p.bytes).SequenceEqual(new long[]{1000000,1000000,3}),"uneven fixed split");
        Need(four.parts[0].file==four.parts[1].file,"dedup");
        Storage.Join(Storage.Current(fixedFolder,"Test"),joined,true,work);Equal(joined,fixedData);
        foreach(int n in new int[]{0,1,131072,1000000,2000000}) {
            var bytes=RandomFile(n); File.WriteAllBytes(shortFile,bytes);
            Storage.Split(shortFile,fixedFolder,"Test",1000000,true,work);
            Storage.Join(Storage.Current(fixedFolder,"Test"),joined,true,work);Equal(joined,bytes);
        }
        Directory.Delete(root,true);
        Console.WriteLine("PASS. 28 MB: {0} initial pieces; overwrite: {1} new; insertion: {2} new. Round trips, limits, fixed sizes, empty files, Unicode, dedup, cancellation, corruption and destination preservation passed.",one.parts.Count,change,inserted);
    }
}
