using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace AiModel {
 public sealed class Message {
  public string Role {get;set;} public string Content {get;set;}
  public Message(){} public Message(string role,string text){Role=role;Content=text;}
 }
 public sealed class NativeModel {
  public readonly int Context, Dimension, Heads, Layers, Vocabulary;
  public readonly float[] ReferenceLogits;
  public readonly bool QualityChecked;
  readonly Dictionary<string,float[]> weights=new Dictionary<string,float[]>();
  readonly List<byte[]> pieces=new List<byte[]>();
  readonly Dictionary<long,int> ranks=new Dictionary<long,int>();
  readonly List<int[]> merges=new List<int[]>();
  readonly float[][][] keys,values;
  int pos;
  static object[] Arr(object o){return ((IEnumerable)o).Cast<object>().ToArray();}
  static int Num(object x){return Convert.ToInt32(x);}
  static long Pair(int a,int b){return ((long)a<<32)|(uint)b;}
  static Stream Resource(string name){var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name);if(s==null)throw new InvalidDataException("Missing bundled resource "+name);return s;}
  public NativeModel(){
   Dictionary<string,object> root;
   using(var reader=new StreamReader(Resource("AiModel.Config")))root=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(reader.ReadToEnd());
   var cfg=(Dictionary<string,object>)root["config"];
   QualityChecked=root.ContainsKey("quality_checked")&&Convert.ToBoolean(root["quality_checked"]);
   if(root.ContainsKey("reference_logits"))ReferenceLogits=Arr(root["reference_logits"]).Select(x=>Convert.ToSingle(x)).ToArray();
   Context=Num(cfg["context"]);Dimension=Num(cfg["dim"]);Heads=Num(cfg["heads"]);Layers=Num(cfg["layers"]);Vocabulary=Num(cfg["vocab_size"]);
   if(Context<8||Dimension<1||Heads<1||Layers<1||Dimension%Heads!=0||(Dimension/Heads)%2!=0)throw new InvalidDataException("Invalid model dimensions");
   for(int i=0;i<7;i++)pieces.Add(null);
   for(int i=0;i<256;i++)pieces.Add(new[]{(byte)i});
   foreach(var item in Arr(root["merges"])){
    var a=Arr(item).Select(Num).ToArray();
    if(a.Length!=2||a.Any(x=>x<7||x>=pieces.Count))throw new InvalidDataException("Invalid tokenizer");
    ranks.Add(Pair(a[0],a[1]),merges.Count);merges.Add(a);pieces.Add(pieces[a[0]].Concat(pieces[a[1]]).ToArray());
   }
   if(pieces.Count!=Vocabulary)throw new InvalidDataException("Tokenizer size mismatch");
   byte[] bytes;using(var s=Resource("AiModel.Weights"))using(var m=new MemoryStream()){s.CopyTo(m);bytes=m.ToArray();}
   if(root.ContainsKey("sha256"))using(var sha=SHA256.Create()){
    string actual=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
    if(actual!=(string)root["sha256"])throw new InvalidDataException("Model checksum mismatch");
   }
   if(bytes.Length%4!=0||!BitConverter.IsLittleEndian)throw new InvalidDataException("Invalid weight encoding");
   var f=new float[bytes.Length/4];Buffer.BlockCopy(bytes,0,f,0,bytes.Length);
   int offset=0;
   foreach(var item in Arr(root["layout"])){
    var a=Arr(item);string name=(string)a[0];int at=Num(a[1]),length=Num(a[2]);
    if(at!=offset||length<1||length>f.Length-at)throw new InvalidDataException("Invalid tensor layout");
    var tensor=new float[length];Array.Copy(f,at,tensor,0,length);if(tensor.Any(v=>float.IsNaN(v)||float.IsInfinity(v)))throw new InvalidDataException("Nonfinite weights");weights.Add(name,tensor);offset+=length;
   }
   if(offset!=f.Length)throw new InvalidDataException("Unexpected trailing weight data");
   Check("embed.weight",Vocabulary*Dimension);Check("norm.weight",Dimension);
   for(int l=0;l<Layers;l++){string p="blocks."+l+".";int h=weights[p+"gate.weight"].Length/Dimension;
    Check(p+"n1.weight",Dimension);Check(p+"n2.weight",Dimension);Check(p+"attn.qkv.weight",3*Dimension*Dimension);Check(p+"attn.out.weight",Dimension*Dimension);Check(p+"gate.weight",h*Dimension);Check(p+"up.weight",h*Dimension);Check(p+"down.weight",Dimension*h);}
   keys=new float[Layers][][];values=new float[Layers][][];for(int l=0;l<Layers;l++){keys[l]=new float[Context][];values[l]=new float[Context][];}
  }
  void Check(string name,int length){if(!weights.ContainsKey(name)||weights[name].Length!=length)throw new InvalidDataException("Incorrect tensor shape: "+name);}
  public List<int> Encode(string text){
   var result=new List<int>();foreach(Match part in Regex.Matches(text,@"\s+|[\p{L}\p{N}_]+|[^\p{L}\p{N}_\s]+")){
    var ids=Encoding.UTF8.GetBytes(part.Value).Select(x=>(int)x+7).ToList();
    while(ids.Count>1){int best=int.MaxValue;for(int i=0;i<ids.Count-1;i++){int rank;if(ranks.TryGetValue(Pair(ids[i],ids[i+1]),out rank)&&rank<best)best=rank;}
     if(best==int.MaxValue)break;var m=merges[best];var next=new List<int>();
     for(int i=0;i<ids.Count;i++){if(i+1<ids.Count&&ids[i]==m[0]&&ids[i+1]==m[1]){next.Add(263+best);i++;}else next.Add(ids[i]);}ids=next;
    }result.AddRange(ids);
   }return result;
  }
  public string Decode(IEnumerable<int> tokens){var b=new List<byte>();foreach(int t in tokens)if(t>=7&&t<pieces.Count)b.AddRange(pieces[t]);return Encoding.UTF8.GetString(b.ToArray());}
  public List<int> Prompt(IList<Message> messages){
   int budget=Context-Math.Min(64,Math.Max(4,Context/2));var ids=new List<int>();
   for(int i=messages.Count-1;i>=0;i--){var m=messages[i];var part=new List<int>{m.Role=="user"?4:m.Role=="system"?3:5};part.AddRange(Encode(m.Content));part.Add(6);
    if(part.Count+ids.Count+2>budget){if(ids.Count==0){ids.Add(part[0]);ids.AddRange(part.Skip(part.Count-(budget-3)));}break;}ids.InsertRange(0,part);
   }ids.Insert(0,1);ids.Add(5);return ids;
  }
  static float[] Norm(float[] x,float[] w){double sum=0;for(int i=0;i<x.Length;i++)sum+=(double)x[i]*x[i];double s=1/Math.Sqrt(sum/x.Length+1e-6);var y=new float[x.Length];for(int i=0;i<x.Length;i++)y[i]=(float)(x[i]*s*w[i]);return y;}
  static float[] Linear(float[] x,float[] w){int n=x.Length;var y=new float[w.Length/n];for(int i=0;i<y.Length;i++){double s=0;int off=i*n;for(int j=0;j<n;j++)s+=(double)w[off+j]*x[j];y[i]=(float)s;}return y;}
  static void Add(float[] a,float[] b){for(int i=0;i<a.Length;i++)a[i]+=b[i];}
  static void Rotate(float[] v,int i,double c,double s){double a=v[i],b=v[i+1];v[i]=(float)(a*c-b*s);v[i+1]=(float)(a*s+b*c);}
  float[] Step(int token){
   int d=Dimension,h=Heads,hd=d/h,t=pos++;if(t>=Context||token<0||token>=Vocabulary)throw new InvalidOperationException("Context or token out of range");
   var x=new float[d];Array.Copy(weights["embed.weight"],token*d,x,0,d);
   for(int l=0;l<Layers;l++){
    string p="blocks."+l+".";var z=Norm(x,weights[p+"n1.weight"]);var qkv=Linear(z,weights[p+"attn.qkv.weight"]);
    var q=new float[d];var k=new float[d];var v=new float[d];Array.Copy(qkv,0,q,0,d);Array.Copy(qkv,d,k,0,d);Array.Copy(qkv,2*d,v,0,d);
    for(int a=0;a<h;a++)for(int j=0;j<hd;j+=2){double theta=t/Math.Pow(10000,(double)j/hd);int i=a*hd+j;Rotate(q,i,Math.Cos(theta),Math.Sin(theta));Rotate(k,i,Math.Cos(theta),Math.Sin(theta));}
    keys[l][t]=k;values[l][t]=v;var att=new float[d];
    for(int a=0;a<h;a++){int off=a*hd;var scores=new double[t+1];double max=double.NegativeInfinity;
     for(int b=0;b<=t;b++){double s=0;for(int j=0;j<hd;j++)s+=(double)q[off+j]*keys[l][b][off+j];scores[b]=s/Math.Sqrt(hd);max=Math.Max(max,scores[b]);}
     double den=0;for(int b=0;b<=t;b++){scores[b]=Math.Exp(scores[b]-max);den+=scores[b];}
     for(int b=0;b<=t;b++){double s=scores[b]/den;for(int j=0;j<hd;j++)att[off+j]+=(float)(s*values[l][b][off+j]);}
    }
    Add(x,Linear(att,weights[p+"attn.out.weight"]));z=Norm(x,weights[p+"n2.weight"]);var g=Linear(z,weights[p+"gate.weight"]);var u=Linear(z,weights[p+"up.weight"]);
    for(int i=0;i<g.Length;i++)g[i]=(float)(g[i]/(1+Math.Exp(-g[i]))*u[i]);Add(x,Linear(g,weights[p+"down.weight"]));
   }
   return Linear(Norm(x,weights["norm.weight"]),weights["embed.weight"]);
  }
  public float[] Predict(IEnumerable<int> tokens,CancellationToken ct){pos=0;float[] logits=null;foreach(int t in tokens){ct.ThrowIfCancellationRequested();logits=Step(t);}if(logits==null)throw new ArgumentException("Empty context");return logits;}
  public string Generate(IList<Message> conversation,Action<string> update,CancellationToken ct){
   var seq=Prompt(conversation);var logits=Predict(seq,ct);var output=new List<int>();
   int limit=Math.Min(96,Context-seq.Count);
   for(int i=0;i<limit;i++){ct.ThrowIfCancellationRequested();foreach(int special in new[]{0,1,3,4,5})logits[special]=float.NegativeInfinity;
    int best=0;for(int j=1;j<logits.Length;j++)if(logits[j]>logits[best])best=j;
    if(best==2||best==6)break;output.Add(best);
    if(output.Count>=8&&output.Skip(output.Count-4).SequenceEqual(output.Skip(output.Count-8).Take(4))){output.RemoveRange(output.Count-4,4);break;}
    string partial=Decode(output);if(!partial.EndsWith("\uFFFD"))update(partial);
    if(i+1<limit)logits=Step(best);
   }return Decode(output).Trim();
  }
 }
}