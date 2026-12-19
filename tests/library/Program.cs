// dotnet run -c Release -- <mod> <ffmpeg> <summary.tsv> <charts> [<charts> ...]
// Read-only input directories. Each worker owns an isolated temporary export.
using BingChart;
using System.Security.Cryptography;
using System.Globalization;
CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
var charts=args.Skip(3).SelectMany(folder=>Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories))
    .Where(p=>Path.GetExtension(p).ToLowerInvariant() is ".adofai" or ".adofa")
    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p=>p,StringComparer.Ordinal).ToArray();
var ice=Path.Combine(args[0],"audio","冰.wav");
var tmp=Directory.CreateTempSubdirectory("BingLibrary-");
string Digest(string path) {using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f));}
int done=0,fail=0;
var writeLock=new object();
File.WriteAllText(args[2],"No\tFolder\tChart\tSong\tChartID\tAudioID\tNotes\tClose\tDetected\tHz05\tHz50\tHz95\tLow\tHigh\tJumps\tSkipped\tGroups\tFollowers\tPulseRuns\tPulseNotes\tRaised\tSampleMs\tResult\n");
Console.WriteLine("Inputs "+charts.Length);
Parallel.For(0,charts.Length,new ParallelOptions{MaxDegreeOfParallelism=4},i=>{
    var file=charts[i];var dir=tmp.CreateSubdirectory(i.ToString());
    var row=new string[23];
    row[0]=(i+1).ToString();row[1]=Path.GetFileName(Path.GetDirectoryName(file));row[2]=Path.GetFileName(file);
    try{
        row[4]=Digest(file);
        var c=ChartReader.Load(file)??throw new Exception("unsupported chart");
        row[3]=c.Song;var audio=LevelFiles.Song(file,c.SongFilename);
        row[5]=audio==null?"":Digest(audio);
        row[6]=c.Notes.Count.ToString();
        row[7]=c.Notes.Zip(c.Notes.Skip(1),(x,y)=>y.Time-x.Time).Count(x=>x<.045).ToString();
        var opt=new Config().ToOptions();
        var r=IceChartBuilder.Build(c,audio,ice,args[1],dir.FullName,opt);
        if(!r.Ok)throw new Exception(r.Error);
        var notes=r.Chart.Notes;
        var hz=notes.Where(n=>n.AudioHz>0).Select(n=>n.AudioHz).Order().ToArray();
        row[8]=hz.Length.ToString();
        double Q(double d)=>hz.Length>0?hz[(int)(d*hz.Length)]:0;
        row[9]=$"{Q(.05):F1}";row[10]=$"{Q(.5):F1}";row[11]=$"{Q(.95):F1}";
        row[12]=notes.Count(n=>n.Semitone < -12).ToString();
        row[13]=notes.Count(n=>n.Semitone > 18).ToString();
        row[14]=notes.Zip(notes.Skip(1),(x,y)=>Math.Abs(y.Semitone-x.Semitone)).Count(x=>x>=11.75).ToString();
        row[15]=notes.Count(n=>n.AudioHz<=0).ToString();
        foreach(string artifact in new[]{"ice_only.wav","ice.wav","ice.ogg","report.txt"})
            if(new FileInfo(Path.Combine(dir.FullName,artifact)).Length<44)throw new Exception("empty "+artifact);
        row[16]=r.Chart.CloseGroups.ToString();row[17]=r.Chart.CloseFollowers.ToString();
        row[18]=r.Chart.PulseRuns.ToString();row[19]=r.Chart.PulseNotes.ToString();
        row[20]=r.Chart.RaisedGroups.ToString();row[21]=$"{1000*r.Chart.SampleShift:F2}";
        row[22]=audio==null?"rhythm-only":"OK";
    }catch(Exception e){row[22]=e.Message;Interlocked.Increment(ref fail);}
    finally{dir.Delete(true);}
    lock(writeLock){
        File.AppendAllText(args[2],string.Join("\t",row.Select(x=>(x??"").Replace("\n"," ").Replace("\r"," ").Replace("\t"," ")))+"\n");
        if(++done%20==0)Console.WriteLine($"{done}/{charts.Length} failed {fail}");
    }
});
tmp.Delete();
Console.WriteLine($"Total {done} failed {fail}");
return fail>0?1:0;
