using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if(args.Length!=4)throw new ArgumentException("Usage: AssemblyAudit OLD.dll V25.dll RC.dll OUTPUT");
var output=Path.GetFullPath(args[3]);Directory.CreateDirectory(output);
var json=new JsonSerializerOptions{WriteIndented=true};
void Save(string file,object value)=>File.WriteAllText(Path.Combine(output,file),JsonSerializer.Serialize(value,json));
string Hash(string s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
string HashFile(string p)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)));
static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> ts)
{
    foreach(var t in ts){yield return t;foreach(var n in Types(t.NestedTypes))yield return n;}
}
static string Attribute(CustomAttribute a)=>a.AttributeType.FullName+":"+Convert.ToHexString(a.GetBlob());
static string[] Attributes(ICustomAttributeProvider p)=>p.CustomAttributes.Select(Attribute).Order(StringComparer.Ordinal).ToArray();
static string Generic(GenericParameter p)=>p.Position+":"+p.Attributes+":"+string.Join(",",p.Constraints.Select(x=>x.ConstraintType.FullName).Order(StringComparer.Ordinal));
Inventory Read(string path)
{
    using var asm=AssemblyDefinition.ReadAssembly(path,new ReaderParameters{ReadingMode=ReadingMode.Deferred,ReadSymbols=false});
    if(asm.Modules.Count!=1)throw new InvalidDataException("Unexpected multi-module assembly.");
    var module=asm.MainModule;var types=Types(module.Types).ToArray();
    var methods=new List<MethodEntry>();var typeEntries=new List<TypeEntry>();
    foreach(var t in types){
        var fields=t.Fields.Select(f=>new {f.FullName,attributes=f.Attributes.ToString(),constant=f.HasConstant?Convert.ToString(f.Constant,CultureInfo.InvariantCulture):null,initialValue=Convert.ToHexString(f.InitialValue??Array.Empty<byte>()),customAttributes=Attributes(f)}).OrderBy(x=>x.FullName,StringComparer.Ordinal).ToArray();
        var props=t.Properties.Select(p=>new{p.FullName,attributes=p.Attributes.ToString(),get=p.GetMethod?.FullName,set=p.SetMethod?.FullName,customAttributes=Attributes(p)}).OrderBy(x=>x.FullName,StringComparer.Ordinal).ToArray();
        var events=t.Events.Select(e=>new{e.FullName,attributes=e.Attributes.ToString(),add=e.AddMethod?.FullName,remove=e.RemoveMethod?.FullName,customAttributes=Attributes(e)}).OrderBy(x=>x.FullName,StringComparer.Ordinal).ToArray();
        var shape=JsonSerializer.Serialize(new{attributes=t.Attributes.ToString(),baseType=t.BaseType?.FullName,interfaces=t.Interfaces.Select(i=>i.InterfaceType.FullName).Order(StringComparer.Ordinal).ToArray(),generics=t.GenericParameters.Select(Generic).ToArray(),customAttributes=Attributes(t),fields,props,events});
        typeEntries.Add(new(t.FullName,Hash(shape),shape,t.Methods.Count,t.Fields.Count,t.Properties.Count));
        foreach(var m in t.Methods){
            var signature=m.FullName;
            var metadata=JsonSerializer.Serialize(new{attributes=m.Attributes.ToString(),impl=m.ImplAttributes.ToString(),callingConvention=m.CallingConvention.ToString(),generics=m.GenericParameters.Select(Generic).ToArray(),parameters=m.Parameters.Select(p=>new{p.Name,attributes=p.Attributes.ToString(),type=p.ParameterType.FullName,constant=p.HasConstant?Convert.ToString(p.Constant,CultureInfo.InvariantCulture):null,customAttributes=Attributes(p)}).ToArray(),customAttributes=Attributes(m),overrides=m.Overrides.Select(o=>o.FullName).Order(StringComparer.Ordinal).ToArray()});
            string? body=null;int count=0;
            if(m.HasBody){
                var b=m.Body;var instructions=b.Instructions;count=instructions.Count;
                var indices=instructions.Select((x,i)=>(x,i)).ToDictionary(x=>x.x,x=>x.i);
                int Index(Instruction? i)=>i==null?instructions.Count:indices[i];
                string Operand(object? x)=>x switch {
                    null=>"",Instruction i=>"branch:"+Index(i),Instruction[] a=>"switch:"+string.Join(",",a.Select(Index)),
                    MethodReference mr=>"method:"+mr.FullName,FieldReference fr=>"field:"+fr.FullName,TypeReference tr=>"type:"+tr.FullName,
                    CallSite cs=>"callsite:"+cs.FullName,VariableDefinition v=>"local:"+v.Index,ParameterDefinition p=>"arg:"+p.Index,
                    string s=>"string:"+JsonSerializer.Serialize(s),IFormattable f=>f.ToString(null,CultureInfo.InvariantCulture),_=>throw new InvalidDataException("Unhandled IL operand "+x.GetType())
                };
                // Token-independent instruction identity; branch targets use instruction ordinal.
                // Opcode forms, compiler generated names and local ordering remain significant.
                body=JsonSerializer.Serialize(new{b.InitLocals,b.MaxStackSize,locals=b.Variables.Select(v=>v.VariableType.FullName).ToArray(),
                    instructions=instructions.Select(i=>new{opcode=i.OpCode.Name,operand=Operand(i.Operand)}).ToArray(),
                    handlers=b.ExceptionHandlers.Select(h=>new{kind=h.HandlerType.ToString(),tryStart=Index(h.TryStart),tryEnd=Index(h.TryEnd),handlerStart=Index(h.HandlerStart),handlerEnd=Index(h.HandlerEnd),filterStart=Index(h.FilterStart),catchType=h.CatchType?.FullName}).ToArray()});
            }
            methods.Add(new(t.FullName,signature,m.MetadataToken.ToUInt32(),m.IsPublic||m.IsFamily||m.IsFamilyOrAssembly,Hash(metadata),metadata,body==null?null:Hash(body),body,count));
        }
    }
    return new(asm.Name.FullName,module.Mvid.ToString(),HashFile(path),new FileInfo(path).Length,module.AssemblyReferences.Select(a=>a.FullName).Order(StringComparer.Ordinal).ToArray(),types.Length,methods.Count,methods.Count(m=>m.IlHash!=null),types.Sum(t=>t.Fields.Count),types.Sum(t=>t.Properties.Count),typeEntries.OrderBy(x=>x.Name,StringComparer.Ordinal).ToArray(),methods.OrderBy(x=>x.Signature,StringComparer.Ordinal).ToArray());
}
var old=Read(args[0]);var stable=Read(args[1]);var rc=Read(args[2]);
if(old.TypeCount!=117||old.MethodCount!=570||old.FieldCount!=621||old.PropertyCount!=49)
    throw new InvalidDataException("Pinned ACNH binary metadata inventory does not match previously observed counts.");
Save("acnh2026.inventory.json",old);Save("platform-v25.inventory.json",stable);Save("platform-rc1.inventory.json",rc);
string Csv(string? s)=>"\""+(s??"").Replace("\"","\"\"")+"\"";
object Compare(string label,Inventory left,Inventory right)
{
    var lt=left.Types.ToDictionary(x=>x.Name,StringComparer.Ordinal);var rt=right.Types.ToDictionary(x=>x.Name,StringComparer.Ordinal);
    var lm=left.Methods.ToDictionary(x=>x.Signature,StringComparer.Ordinal);var rm=right.Methods.ToDictionary(x=>x.Signature,StringComparer.Ordinal);
    var types=lt.Keys.Union(rt.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(k=>{
        lt.TryGetValue(k,out var a);rt.TryGetValue(k,out var b);
        return new{name=k,status=a==null?"added":b==null?"removed":a.ShapeHash==b.ShapeHash?"same_shape":"changed_shape",left=a?.ShapeHash,right=b?.ShapeHash};}).ToArray();
    var methods=lm.Keys.Union(rm.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(k=>{
        lm.TryGetValue(k,out var a);rm.TryGetValue(k,out var b);
        string status=a==null?"added":b==null?"removed":a.IlHash==b.IlHash?(a.MetadataHash==b.MetadataHash?"same":"metadata_changed"):"il_changed";
        return new{signature=k,status,leftIl=a?.IlHash,rightIl=b?.IlHash,leftMetadata=a?.MetadataHash,rightMetadata=b?.MetadataHash,leftInstructions=a?.InstructionCount,rightInstructions=b?.InstructionCount,leftVisible=a?.Visible,rightVisible=b?.Visible};}).ToArray();
    var summary=new{label,leftMethods=left.MethodCount,rightMethods=right.MethodCount,leftTypes=left.TypeCount,rightTypes=right.TypeCount,typeCounts=types.GroupBy(x=>x.status).ToDictionary(g=>g.Key,g=>g.Count()),methodCounts=methods.GroupBy(x=>x.status).ToDictionary(g=>g.Key,g=>g.Count()),leftSha256=left.Sha256,rightSha256=right.Sha256};
    Save(label+".diff.json",new{summary,types,methods});
    File.WriteAllLines(Path.Combine(output,label+".methods.csv"),new[]{"signature,status,left_il_hash,right_il_hash,left_instructions,right_instructions,left_visible,right_visible"}.Concat(methods.Select(m=>string.Join(",",Csv(m.signature),m.status,m.leftIl??"",m.rightIl??"",m.leftInstructions?.ToString()??"",m.rightInstructions?.ToString()??"",m.leftVisible?.ToString()??"",m.rightVisible?.ToString()??""))));
    File.WriteAllLines(Path.Combine(output,label+".types.csv"),new[]{"type,status,left_shape_hash,right_shape_hash"}.Concat(types.Select(t=>string.Join(",",Csv(t.name),t.status,t.left??"",t.right??""))));
    return summary;
}
var summaries=new[]{Compare("acnh2026-v25",old,stable),Compare("acnh2026-rc1",old,rc),Compare("v25-rc1",stable,rc)};
var control=Compare("self-control",old,old);
var controlJson=JsonSerializer.SerializeToElement(control);
if(controlJson.GetProperty("methodCounts").GetProperty("same").GetInt32()!=old.MethodCount||controlJson.GetProperty("typeCounts").GetProperty("same_shape").GetInt32()!=old.TypeCount)throw new InvalidDataException("Self comparison failed.");
Save("summary.json",new{schema=1,normalization="symbolic operands and instruction-ordinal branch targets; not semantic equivalence",assemblies=new[]{new{label="acnh2026",old.Name,old.Sha256,old.Bytes,old.TypeCount,old.MethodCount,old.BodyCount,old.FieldCount,old.PropertyCount},new{label="platform-v25",stable.Name,stable.Sha256,stable.Bytes,stable.TypeCount,stable.MethodCount,stable.BodyCount,stable.FieldCount,stable.PropertyCount},new{label="platform-rc1",rc.Name,rc.Sha256,rc.Bytes,rc.TypeCount,rc.MethodCount,rc.BodyCount,rc.FieldCount,rc.PropertyCount}},comparisons=summaries});
Console.WriteLine(File.ReadAllText(Path.Combine(output,"summary.json")));
record TypeEntry(string Name,string ShapeHash,string Shape,int MethodCount,int FieldCount,int PropertyCount);
record MethodEntry(string Type,string Signature,uint Token,bool Visible,string MetadataHash,string Metadata,string? IlHash,string? Il,int InstructionCount);
record Inventory(string Name,string Mvid,string Sha256,long Bytes,string[] References,int TypeCount,int MethodCount,int BodyCount,int FieldCount,int PropertyCount,TypeEntry[] Types,MethodEntry[] Methods);
