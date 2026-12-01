using SysBot.Base.Protocol;
using SysBot.ACNH.Adapter;

static class DodoWireScenarios
{
    const ulong Title=0x01006F8002326000UL;
    // Evidence from pinned original ACNHOrders OffsetHelper.cs; fixture only.
    const uint Online=0x949A748,Code=0xAC1B164;
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    public static async Task<List<object>> RunAsync(){
        var rows=new List<object>();
        for(uint mode=1;mode<=5;mode++)rows.Add(await Run(mode));
        return rows;
    }
    static async Task<object> Run(uint mode){
        Check(Native.Init()==1,"init");Native.Airport(1);Native.Dodo(mode);
        string root=Path.Combine(Path.GetTempPath(),"dodo-wire-"+Guid.NewGuid().ToString("N"));
        using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct=budget.Token;var t=new Sbp2SwitchTransport(new NativeUsb(),true,true);
        try{
            await t.ConnectAsync(ct);var id=await t.FreezeIdentityAsync(1,Title,true,ct);
            var key=Sbp2FreezeDeviceKey.FromIdentity(id);t.Disconnect();
            var store=new OrderCheckpointStore(Path.Combine(root,"orders"));store.Create("existing",key.ToString());
            using var device=new DeviceLifecycleCoordinator(Path.Combine(root,"device")).Open("fixture-slot","existing");
            var expected=new Sbp2DeviceIdentity(1,Title,1,0x2000,0x1000,string.Concat(Enumerable.Repeat("AB",32)));
            // Existing session verification is advisory; synthetic prior scene evidence only.
            var transition=new AirportMonitorResult(AirportMonitorOutcome.Completed,
                new(AirportDirection.Enter,AirportTransitionPhase.Completed,3,2,true,AcnhSceneState.Overworld,DestinationEvidence.Match),TimeSpan.Zero);
            await using var session=await AcnhNativeAirportSession.OpenUsbAsync(new NativeUsb(),device,store,expected,ct);
            var assessment=await session.AssessDodoRestoreAsync(Online,Code,transition,mode==2?"Z2345":"A2345",ct);
            var evidence=assessment.Session??throw new InvalidDataException("missing evidence");
            var want=mode switch{1=>DodoCodeEvidence.Match,2=>DodoCodeEvidence.Mismatch,3=>DodoCodeEvidence.Changed,_=>DodoCodeEvidence.Unknown};
            var online=mode switch{4=>SessionObservation.Inactive,5=>SessionObservation.Unknown,_=>SessionObservation.Active};
            Check(evidence.Code==want&&evidence.Session==online&&evidence.Verified==(mode==1),"session evidence");
            Check(assessment.Decision.Action==DodoRecoveryAction.VerifyExistingSession,"advisory only");
            Check(assessment.Record.RecoveryAttempts==1&&assessment.Record.Checkpoint==DeliveryCheckpoint.BeforeMutation&&store.Load("existing")==assessment.Record,"durable attempt");
            Check(Native.Stat(18)==3&&Native.Stat(19)==(mode==4?0UL:2UL),"sample counts");
            var pending=store.Advance("existing",key.ToString(),assessment.Record.Revision,DeliveryCheckpoint.MutationInFlight,"Synthetic unresolved operation");
            var blocked=await session.AssessDodoRestoreAsync(Online,Code,transition,"A2345",ct);
            Check(blocked.Record==pending&&blocked.Decision.Action==DodoRecoveryAction.RequireReconciliation&&blocked.Session is null,"unresolved order gate");
            Check(Native.Stat(18)==3&&Native.Stat(19)==(mode==4?0UL:2UL),"no repeated reads");
            Check(Native.Stat(4)==0&&Native.Stat(5)==0&&Native.Stat(6)==0&&Native.Stat(15)==0&&Native.Stat(0)==0,"no mutations");
            return new{scenario=mode,code_evidence=evidence.Code.ToString(),online=evidence.Session.ToString(),session_verified=evidence.Verified,
                online_reads=Native.Stat(18),code_reads=Native.Stat(19),recovery_attempts=assessment.Record.RecoveryAttempts,
                unresolved_blocked=true,mutations=0,verified=true};
        }finally{t.Disconnect();Native.Finish();if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
