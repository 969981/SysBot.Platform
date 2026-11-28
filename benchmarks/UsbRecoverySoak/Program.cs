using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SysBot.Base;

if(args.Length!=3)throw new ArgumentException("profile, duration seconds, output JSON");
string profile=args[0];
if(!int.TryParse(args[1],out int duration)||duration<10||duration>7200)throw new ArgumentOutOfRangeException(nameof(duration));
var rows=new List<object>();
static void Check(bool ok,string msg){if(!ok)throw new InvalidDataException(msg);}
static async Task Expect<T>(Func<Task> call) where T:Exception
{
    try{await call();}
    catch(T){return;}
    throw new InvalidDataException("Expected "+typeof(T).Name);
}
foreach(bool dedicated in new[]{false,true}){
    var ep=new FaultEndpoint();
    var usb=new SwitchUSBAsync(1,ep,dedicated);
    var setting=usb.GetType().GetProperty("InitialReadDelayMilliseconds");
    if(setting!=null)setting.SetValue(usb,0);
    else{
        var method=usb.GetType().GetMethod("ConfigureReadPerformance")!;
        var platform=Enum.Parse(method.GetParameters()[0].ParameterType,"PlatformUsb1");
        method.Invoke(usb,new object[]{platform,true,false});
    }
    async Task Probe(){
        var data=await usb.ReadBytesMainAsync(0x10,4,default);
        Check(data.Length==4&&BinaryPrimitives.ReadInt32LittleEndian(data)==ep.Mutations,"readback mismatch");
    }
    usb.Connect();
    bool idleRestart=false;
    try{
        await Probe();
        if(dedicated){
            Thread first=ep.LastThread??throw new InvalidDataException("worker missing");
            // Observe the actual thread exit, not just a time delay.
            Check(await Task.Run(()=>SpinWait.SpinUntil(()=>!first.IsAlive,TimeSpan.FromSeconds(10))),"idle worker did not retire");
            await Probe();
            Check(ep.LastThread!=null&&!ReferenceEquals(first,ep.LastThread),"worker did not restart");
            idleRestart=true;
        }
        var timer=Stopwatch.StartNew();
        using var process=Process.GetCurrentProcess();
        process.Refresh();
        long startWorking=process.WorkingSet64,peakWorking=startWorking;
        long startAllocated=GC.GetTotalAllocatedBytes(true);
        int cycles=0,ambiguous=0,shortHeaders=0,shortPayloads=0,truncated=0,cancelHeaders=0,cancelBefore=0;
        double nextSample=1,nextLog=30,nextMemorySample=0;
        var memorySamples=new List<object>();
        void SampleMemory(){
            process.Refresh();
            var gc=GC.GetGCMemoryInfo();
            memorySamples.Add(new{
                elapsed_seconds=timer.Elapsed.TotalSeconds,
                cycles,
                working_set_bytes=process.WorkingSet64,
                private_memory_bytes=process.PrivateMemorySize64,
                managed_live_estimate_bytes=GC.GetTotalMemory(false),
                gc_heap_at_last_collection_bytes=gc.HeapSizeBytes,
                gc_fragmented_at_last_collection_bytes=gc.FragmentedBytes,
                gc_committed_at_last_collection_bytes=gc.TotalCommittedBytes,
                gen0_collections=GC.CollectionCount(0),
                gen1_collections=GC.CollectionCount(1),
                gen2_collections=GC.CollectionCount(2),
                process_threads=process.Threads.Count,
                threadpool_threads=ThreadPool.ThreadCount,
                threadpool_pending=ThreadPool.PendingWorkItemCount,
                managed_allocated_bytes=GC.GetTotalAllocatedBytes(true)-startAllocated
            });
        }
        SampleMemory();nextMemorySample=30;
        do{
            foreach(var fault in new[]{Fault.ShortHeader,Fault.ShortPayload,Fault.AcceptedMutationThenThrow,Fault.TruncatedResponse,Fault.CancelAfterHeader}){
                int accepted=ep.Commands,commits=ep.Mutations,opens=ep.Opens;
                using var cts=new CancellationTokenSource();
                ep.Inject(fault,cts.Cancel);
                if(fault==Fault.TruncatedResponse){
                    await Expect<IOException>(async()=>{await usb.ReadBytesMainAsync(0x10,4,default);});truncated++;
                }else if(fault==Fault.CancelAfterHeader){
                    await Expect<OperationCanceledException>(async()=>{await usb.WriteBytesMainAsync(new byte[]{9},0x10,cts.Token);});cancelHeaders++;
                }else{
                    await Expect<IOException>(async()=>{await usb.WriteBytesMainAsync(new byte[]{9},0x10,default);});
                    if(fault==Fault.ShortHeader)shortHeaders++;
                    else if(fault==Fault.ShortPayload)shortPayloads++;
                    else ambiguous++;
                }
                int delivered=fault==Fault.AcceptedMutationThenThrow||fault==Fault.TruncatedResponse?1:0;
                Check(ep.Commands==accepted+delivered,"command delivered unexpectedly or replayed");
                Check(ep.Mutations==commits+(fault==Fault.AcceptedMutationThenThrow?1:0),"mutation replayed or unexpected");
                Check(!usb.Connected&&!ep.IsOpen&&ep.Opens==opens,"fault did not quarantine session or auto-opened");
                await Expect<IOException>(async()=>{await usb.WriteBytesMainAsync(new byte[]{9},0x10,default);});
                Check(ep.Commands==accepted+delivered&&ep.Opens==opens,"implicit reconnect or replay");
                usb.Connect();
                Check(ep.Opens==opens+1,"explicit reconnect did not open fresh simulated endpoint");
                await Probe();
                Check(ep.Commands==accepted+delivered+1,"unexpected command after reconnect");
            }
            using(var cts=new CancellationTokenSource()){
                cts.Cancel();int before=ep.Commands;
                await Expect<OperationCanceledException>(async()=>{await usb.WriteBytesMainAsync(new byte[]{9},0x10,cts.Token);});
                Check(usb.Connected&&ep.Commands==before,"pre-send cancellation poisoned session or sent data");cancelBefore++;
            }
            await Probe();cycles++;
            if(timer.Elapsed.TotalSeconds>=nextSample){
                process.Refresh();peakWorking=Math.Max(peakWorking,process.WorkingSet64);nextSample=timer.Elapsed.TotalSeconds+1;
            }
            if(timer.Elapsed.TotalSeconds>=nextMemorySample){
                SampleMemory();nextMemorySample=timer.Elapsed.TotalSeconds+30;
            }
            if(timer.Elapsed.TotalSeconds>=nextLog){
                Console.WriteLine($"progress {profile} dedicated={dedicated} cycles={cycles} elapsed={timer.Elapsed.TotalSeconds:F1}s");
                nextLog=timer.Elapsed.TotalSeconds+30;
            }
            await Task.Delay(10); // bounded host workload, no physical endpoint
        }while(timer.Elapsed.TotalSeconds<duration);
        Check(cycles>0&&ep.Mutations==ambiguous,"ambiguous writes counted exactly once");
        SampleMemory();
        process.Refresh();
        rows.Add(new{memory_samples=memorySamples,mode=dedicated?"dedicated":"threadpool",duration_seconds=timer.Elapsed.TotalSeconds,cycles,
            short_headers=shortHeaders,short_payloads=shortPayloads,ambiguous_mutations=ambiguous,truncated_responses=truncated,
            canceled_after_header=cancelHeaders,canceled_before_send=cancelBefore,
            explicit_opens=ep.Opens,accepted_commands=ep.Commands,mutation_commits=ep.Mutations,
            idle_worker_restart=idleRestart,working_set_start_bytes=startWorking,working_set_end_bytes=process.WorkingSet64,
            working_set_sampled_peak_bytes=Math.Max(peakWorking,process.WorkingSet64),
            managed_allocated_bytes=GC.GetTotalAllocatedBytes(true)-startAllocated,verified=true});
    }finally{usb.Disconnect();}
}
var report=new{schema=1,environment="synthetic_usb_endpoint_fault_injection",hardware_verified=false,
    physical_reconnect_verified=false,profile,requested_seconds_per_mode=duration,
    assembly_sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(SwitchUSBAsync).Assembly.Location))),rows};
string json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true});
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
File.WriteAllText(args[2],json);Console.WriteLine(json);

enum Fault{None,ShortHeader,ShortPayload,AcceptedMutationThenThrow,TruncatedResponse,CancelAfterHeader}
sealed class FaultEndpoint:IUsbEndpointChannel{
    private int declared,position,available;
    private readonly byte[] frame=new byte[8];
    private Fault fault;
    private Action? cancel;
    public bool IsOpen{get;private set;}
    public int Opens{get;private set;}
    public int Commands{get;private set;}
    public int Mutations{get;private set;}
    public Thread? LastThread{get;private set;}
    public void Open(){IsOpen=true;Opens++;declared=position=available=0;fault=Fault.None;cancel=null;}
    public void Close(){IsOpen=false;declared=position=available=0;fault=Fault.None;cancel=null;}
    public void Inject(Fault next,Action onCancel){if(!IsOpen||declared!=0||available!=position)throw new IOException("dirty session");fault=next;cancel=onCancel;}
    public int Write(byte[] buffer,int timeoutMs){
        if(!IsOpen||available!=position)throw new IOException("closed or pending response");
        LastThread=Thread.CurrentThread;
        if(declared==0){
            if(buffer.Length!=4)throw new IOException("bad header");
            if(fault==Fault.ShortHeader)return 3;
            declared=BinaryPrimitives.ReadInt32LittleEndian(buffer);
            if(declared<3)throw new IOException("bad length");
            if(fault==Fault.CancelAfterHeader)cancel?.Invoke();
            return 4;
        }
        if(buffer.Length!=declared-2)throw new IOException("bad payload length");
        if(fault==Fault.ShortPayload)return buffer.Length-1;
        string command=Encoding.ASCII.GetString(buffer);
        if(fault==Fault.CancelAfterHeader)throw new InvalidDataException("payload sent after header cancellation");
        declared=0;Commands++;
        if(command.StartsWith("pokeMain ",StringComparison.Ordinal)){
            Mutations++;
            if(fault==Fault.AcceptedMutationThenThrow)throw new IOException("simulated driver failure after mutation accepted");
        }else if(command.StartsWith("peekMain ",StringComparison.Ordinal)){
            BinaryPrimitives.WriteInt32LittleEndian(frame,4);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4),Mutations);
            position=0;available=fault==Fault.TruncatedResponse?5:8;
        }else throw new InvalidDataException("unexpected command "+command);
        return buffer.Length;
    }
    public int Read(byte[] buffer,int offset,int count,int timeoutMs){
        if(!IsOpen||available==position)throw new IOException("simulated read interruption");
        LastThread=Thread.CurrentThread;
        int n=Math.Min(count,available-position);
        Buffer.BlockCopy(frame,position,buffer,offset,n);position+=n;return n;
    }
}
