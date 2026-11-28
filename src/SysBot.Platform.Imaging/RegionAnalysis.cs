namespace SysBot.Platform.Imaging;

public readonly record struct Rgb24Frame(int Width,int Height,ReadOnlyMemory<byte> Pixels);
public readonly record struct ImageRegion(int X,int Y,int Width,int Height);
public readonly record struct RgbColor(byte R,byte G,byte B);
public readonly record struct MeanRgb(double R,double G,double B)
{
    public double Distance(RgbColor color)=>Math.Abs(R-color.R)+Math.Abs(G-color.G)+Math.Abs(B-color.B);
    public bool Within(RgbColor color,int tolerance)
    {
        if(tolerance is <0 or >255)throw new ArgumentOutOfRangeException(nameof(tolerance));
        return Math.Abs(R-color.R)<=tolerance&&Math.Abs(G-color.G)<=tolerance&&Math.Abs(B-color.B)<=tolerance;
    }
}
public readonly record struct ColorRegionRule(ImageRegion Region,RgbColor Expected,int Tolerance);
public readonly record struct ColorRegionResult(MeanRgb Mean,double Distance,bool Matches);
public readonly record struct PixelMatch(int MatchingPixels,int TotalPixels)
{
    public double Fraction=>(double)MatchingPixels/TotalPixels;
}
/// <summary>Decoder-independent RGB24 image analysis. Caller owns immutable frame memory
/// for the duration of each synchronous call. No capture, game or SDK dependency.</summary>
public static class RegionAnalysis
{
    private static void CheckFrame(Rgb24Frame f)
    {
        if(f.Width is <1 or >4096||f.Height is <1 or >4096||f.Pixels.Length!=checked(f.Width*f.Height*3))
            throw new ArgumentException("Invalid RGB24 frame dimensions.");
    }
    private static void CheckRegion(Rgb24Frame f,ImageRegion r)
    {
        if(r.X<0||r.Y<0||r.Width<1||r.Height<1||r.Width>f.Width-r.X||r.Height>f.Height-r.Y)
            throw new ArgumentException("Region outside frame.");
    }
    public static MeanRgb Average(Rgb24Frame f,ImageRegion r)
    {
        CheckFrame(f);CheckRegion(f,r);
        long red=0,green=0,blue=0;var pixels=f.Pixels.Span;
        for(int y=r.Y;y<r.Y+r.Height;y++){
            int start=(y*f.Width+r.X)*3,end=start+r.Width*3;
            for(int i=start;i<end;i+=3){red+=pixels[i];green+=pixels[i+1];blue+=pixels[i+2];}
        }
        double count=checked(r.Width*r.Height);
        return new(red/count,green/count,blue/count);
    }
    /// <summary>Historical 2026 DLL integer mean for valid RGB24 regions.</summary>
    public static RgbColor GetColorOfRect(Rgb24Frame frame,ImageRegion region)
    {
        var mean=Average(frame,region);
        return new((byte)mean.R,(byte)mean.G,(byte)mean.B);
    }
    public static ColorRegionResult CompareColorLegacy2026(Rgb24Frame frame,ColorRegionRule rule)
    {
        var color=GetColorOfRect(frame,rule.Region);
        var mean=new MeanRgb(color.R,color.G,color.B);
        return new(mean,mean.Distance(rule.Expected),mean.Within(rule.Expected,rule.Tolerance));
    }
    public static bool AllRegionsMatchLegacy2026(Rgb24Frame frame,IReadOnlyList<ColorRegionRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);CheckFrame(frame);
        if(rules.Count is <1 or >64)throw new ArgumentException("Expected 1..64 regions.");
        for(int i=0;i<rules.Count;i++)if(!CompareColorLegacy2026(frame,rules[i]).Matches)return false;
        return true;
    }
    public static ColorRegionResult CompareColor(Rgb24Frame f,ColorRegionRule rule)
    {
        var avg=Average(f,rule.Region);
        return new(avg,avg.Distance(rule.Expected),avg.Within(rule.Expected,rule.Tolerance));
    }
    /// <summary>Every rule is evaluated against the same frame; empty rules are rejected.</summary>
    public static bool AllRegionsMatch(Rgb24Frame f,IReadOnlyList<ColorRegionRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        CheckFrame(f);int count=rules.Count;
        if(count is <1 or >64)throw new ArgumentException("Expected 1..64 regions.");
        bool result=true;
        for(int i=0;i<count;i++)result &= CompareColor(f,rules[i]).Matches;
        return result;
    }
    public static PixelMatch ComparePixels(Rgb24Frame actual,Rgb24Frame expected,ImageRegion r,int tolerance)
    {
        CheckFrame(actual);CheckFrame(expected);CheckRegion(actual,r);
        if(actual.Width!=expected.Width||actual.Height!=expected.Height||tolerance is <0 or >255)
            throw new ArgumentException("Invalid reference dimensions or tolerance.");
        var a=actual.Pixels.Span;var b=expected.Pixels.Span;int matched=0;
        for(int y=r.Y;y<r.Y+r.Height;y++){
            int start=(y*actual.Width+r.X)*3,end=start+r.Width*3;
            for(int i=start;i<end;i+=3)
                if(Math.Abs(a[i]-b[i])<=tolerance&&Math.Abs(a[i+1]-b[i+1])<=tolerance&&Math.Abs(a[i+2]-b[i+2])<=tolerance)matched++;
        }
        return new(matched,checked(r.Width*r.Height));
    }
}
