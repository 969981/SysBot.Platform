using SysBot.Base.Protocol;

namespace SysBot.ACNH.Adapter;

/// <summary>Compile one continuous hold into adjacent identical firmware states.
/// No inserted neutral gaps; the sequence ends neutral in firmware. Longer than
/// 1000ms is explicitly unsupported, never silently split into separate requests.</summary>
public static class NativeHidSequence
{
    public static Sbp2ControllerStep[] Compile(params Sbp2ControllerStep[] actions){
        ArgumentNullException.ThrowIfNull(actions);
        if(actions.Length is <1 or >16)throw new ArgumentException("Expected 1..16 actions.");
        var steps=new List<Sbp2ControllerStep>();int total=0;
        foreach(var action in actions){
            if(action.DurationMs<1||action.DurationMs>1000-total)throw new ArgumentException("Continuous HID budget exceeds 1000 ms.");
            total+=action.DurationMs;
            for(int remaining=action.DurationMs;remaining>0;){
                int duration=Math.Min(remaining,250);steps.Add(new(duration,action.State));remaining-=duration;
            }
        }
        var result=steps.ToArray();_=Sbp2HidCodec.EncodeSequence(result);return result;
    }
}
