using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
namespace AiModel {
 static class Tests {
  static void Require(bool b,string name){if(!b)throw new Exception("Test failed: "+name);}
  public static void Run(){
   var m=new NativeModel();
   foreach(string s in new[]{"Hello!","Café \u2603", "你好", "multiple  spaces\nand punctuation!"})Require(m.Decode(m.Encode(s))==s,"BPE round trip");
   var prompt=m.Prompt(new List<Message>{new Message("user","Hello!")});
   Require(prompt.SequenceEqual(new[]{1,4,381,40,6,5}),"reference prompt tokens");
   var logits=m.Predict(prompt,CancellationToken.None);
   var reference=m.ReferenceLogits==null?new[]{-7.93680334,-0.34518155,-8.00994492,-7.56721735,-0.05079449,0.91629422,-2.54193854,-7.72243118}:m.ReferenceLogits.Select(x=>(double)x).ToArray();
   for(int i=0;i<reference.Length;i++)Require(Math.Abs(logits[i]-reference[i])<0.003,"reference logits "+i);
   Require(m.Prompt(new List<Message>{new Message("user",new string('x',10000))}).Count<=m.Context,"context limit");
   var c=new CancellationTokenSource();c.Cancel();bool cancelled=false;try{m.Predict(prompt,c.Token);}catch(OperationCanceledException){cancelled=true;}Require(cancelled,"cancel");
   var reply=m.Generate(new List<Message>{new Message("user","Hello!")},s=>{},CancellationToken.None);Require(reply.Length>0,"generate");
   if(m.QualityChecked){
    foreach(var q in new[]{"hello","hey","heu","are you","what are you?"}){var response=m.Generate(new List<Message>{new Message("user",q)},s=>{},CancellationToken.None).ToLowerInvariant();Require(response.Length>=5&&response.Length<=300,"reply length: "+q);Require(response.IndexOf("\uFFFD",StringComparison.Ordinal)<0,"valid text: "+q);if(q.Contains("you"))Require(response.Contains("model")||response.Contains("assistant"),"identity: "+q);else Require(response.Contains("hi")||response.Contains("hello")||response.Contains("hey"),"greeting: "+q);}
    var conversation=new List<Message>{new Message("user","hello"),new Message("assistant","Hello! How can I help?"),new Message("user","are you")};var follow=m.Generate(conversation,s=>{},CancellationToken.None).ToLowerInvariant();Require(follow.Contains("model")||follow.Contains("assistant"),"multi-turn identity");
   }
   Console.WriteLine("All native inference tests passed.");
  }
 }
}