using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace AiModel {
 public sealed class Chat {
  public string Id{get;set;} public string Title{get;set;} public List<Message> Messages{get;set;}
  public Chat(){Id=Guid.NewGuid().ToString("N");Title="New chat";Messages=new List<Message>();}
  public override string ToString(){return Title;}
 }
 static class Program {
  [STAThread] static int Main(string[] args){
   if(args.Length>0&&args[0]=="--self-test"){try{Tests.Run();return 0;}catch(Exception e){File.WriteAllText("self-test-error.txt",e.ToString());return 1;}}
   Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
   try{Application.Run(new ChatWindow(new NativeModel()));return 0;}
   catch(Exception e){MessageBox.Show(e.Message,"Ai-model could not start",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
  }
 }
 public sealed class ChatWindow:Form {
  static readonly Color Bg=Color.FromArgb(20,22,28),Side=Color.FromArgb(27,30,38),PanelColor=Color.FromArgb(37,41,51),Ink=Color.FromArgb(235,238,245),Muted=Color.FromArgb(158,168,185),Accent=Color.FromArgb(129,115,245);
  readonly NativeModel model;
  readonly ListBox chats=new ListBox();readonly RichTextBox log=new RichTextBox();readonly TextBox input=new TextBox();
  readonly Button send,stop,add,remove,copy;readonly Label status,heading;
  readonly List<Chat> history;Chat current;CancellationTokenSource cancellation;bool busy,closing;
  readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Ai-model","chats.json");
  readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16777216};
  public ChatWindow(NativeModel model){
   this.model=model;Text="Ai-model";StartPosition=FormStartPosition.CenterScreen;Size=new Size(1080,740);MinimumSize=new Size(720,500);
   Font=new Font("Segoe UI",10);BackColor=Bg;ForeColor=Ink;AutoScaleMode=AutoScaleMode.Dpi;
   var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,BackColor=Bg};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,235));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(layout);
   var sidebar=new TableLayoutPanel{Dock=DockStyle.Fill,BackColor=Side,Padding=new Padding(14),RowCount=6,ColumnCount=1};
   sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute,58));sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute,43));sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute,28));sidebar.RowStyles.Add(new RowStyle(SizeType.Percent,100));sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute,42));sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute,46));layout.Controls.Add(sidebar,0,0);
   sidebar.Controls.Add(new Label{Text="Ai-model",Font=new Font("Segoe UI",22,FontStyle.Bold),Dock=DockStyle.Fill,ForeColor=Ink,TextAlign=ContentAlignment.MiddleLeft},0,0);
   add=MakeButton("+  New chat",Accent);sidebar.Controls.Add(add,0,1);
   sidebar.Controls.Add(new Label{Text="CONVERSATIONS",ForeColor=Muted,Font=new Font("Segoe UI",9),Dock=DockStyle.Fill,TextAlign=ContentAlignment.BottomLeft},0,2);
   chats.Dock=DockStyle.Fill;chats.BackColor=Side;chats.ForeColor=Ink;chats.BorderStyle=BorderStyle.None;chats.IntegralHeight=false;chats.Font=new Font("Segoe UI",11);sidebar.Controls.Add(chats,0,3);
   remove=MakeButton("Delete chat",PanelColor);sidebar.Controls.Add(remove,0,4);
   sidebar.Controls.Add(new Label{Text="LOCAL • OFFLINE\r\nExperimental model",ForeColor=Muted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,5);
   var main=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(24,12,24,14),ColumnCount=1,RowCount=5,BackColor=Bg};
   main.RowStyles.Add(new RowStyle(SizeType.Absolute,46));main.RowStyles.Add(new RowStyle(SizeType.Percent,100));main.RowStyles.Add(new RowStyle(SizeType.Absolute,25));main.RowStyles.Add(new RowStyle(SizeType.Absolute,86));main.RowStyles.Add(new RowStyle(SizeType.Absolute,42));layout.Controls.Add(main,1,0);
   var top=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1};top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));top.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,114));main.Controls.Add(top,0,0);
   heading=new Label{Text="New chat",Font=new Font("Segoe UI",17,FontStyle.Bold),ForeColor=Ink,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};top.Controls.Add(heading,0,0);
   copy=MakeButton("Copy chat",PanelColor);top.Controls.Add(copy,1,0);
   log.Dock=DockStyle.Fill;log.BackColor=Bg;log.ForeColor=Ink;log.BorderStyle=BorderStyle.None;log.ReadOnly=true;log.DetectUrls=false;log.Font=new Font("Segoe UI",11);log.HideSelection=false;main.Controls.Add(log,0,1);
   status=new Label{Text="Ready • Experimental model may give incorrect answers.",ForeColor=Muted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};main.Controls.Add(status,0,2);
   input.Dock=DockStyle.Fill;input.Multiline=true;input.AcceptsReturn=true;input.ScrollBars=ScrollBars.Vertical;input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=PanelColor;input.ForeColor=Ink;input.Font=new Font("Segoe UI",12);input.MaxLength=4000;main.Controls.Add(input,0,3);
   var footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1};footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,8));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,110));main.Controls.Add(footer,0,4);
   footer.Controls.Add(new Label{Text="Enter to send • Shift+Enter for a new line",ForeColor=Muted,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,0);
   stop=MakeButton("Stop",PanelColor);stop.Enabled=false;footer.Controls.Add(stop,1,0);send=MakeButton("Send",Accent);footer.Controls.Add(send,3,0);
   history=LoadHistory();if(history.Count==0)history.Add(new Chat());
   add.Click+=(s,e)=>{if(!busy){var c=new Chat();history.Insert(0,c);RefreshChats(c);SaveHistory();input.Focus();}};
   remove.Click+=(s,e)=>{if(busy||current==null)return;if(MessageBox.Show("Delete this conversation?","Delete chat",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;history.Remove(current);if(history.Count==0)history.Add(new Chat());RefreshChats(history[0]);SaveHistory();};
   chats.SelectedIndexChanged+=(s,e)=>{if(!busy&&chats.SelectedItem is Chat){current=(Chat)chats.SelectedItem;Render();}};
   copy.Click+=(s,e)=>{if(log.TextLength>0)try{Clipboard.SetText(log.Text);}catch(System.Runtime.InteropServices.ExternalException){status.Text="Clipboard unavailable. Try again.";}};send.Click+=async(s,e)=>await Submit();
   stop.Click+=(s,e)=>{if(cancellation!=null)cancellation.Cancel();};
   input.KeyDown+=async(s,e)=>{if(e.KeyCode==Keys.Enter&&!e.Shift){e.SuppressKeyPress=true;await Submit();}};
   RefreshChats(history[0]);Shown+=(s,e)=>input.Focus();
   FormClosing+=(s,e)=>{if(busy){e.Cancel=true;closing=true;if(cancellation!=null)cancellation.Cancel();}else SaveHistory();};
  }
  Button MakeButton(string text,Color back){var b=new Button{Text=text,Dock=DockStyle.Fill,FlatStyle=FlatStyle.Flat,BackColor=back,ForeColor=Ink,Cursor=Cursors.Hand,Font=new Font("Segoe UI",10,FontStyle.Bold),Margin=new Padding(0,4,0,4)};b.FlatAppearance.BorderSize=0;return b;}
  List<Chat> LoadHistory(){try{if(File.Exists(path)){var list=json.Deserialize<List<Chat>>(File.ReadAllText(path));if(list!=null)return list.Where(x=>x!=null&&x.Messages!=null&&x.Messages.All(m=>m!=null&&m.Content!=null)).ToList();}}catch(Exception){status.Text="Saved conversations could not be read; the original file was preserved.";try{File.Copy(path,path+".unreadable-"+DateTime.UtcNow.Ticks);}catch(Exception){}}return new List<Chat>();}
  void SaveHistory(){try{Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+".tmp";File.WriteAllText(tmp,json.Serialize(history));if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}catch(Exception){status.Text="Could not save conversations.";}}
  void RefreshChats(Chat selected){chats.BeginUpdate();chats.Items.Clear();foreach(var c in history)chats.Items.Add(c);chats.EndUpdate();current=selected;chats.SelectedItem=selected;Render();}
  void AddText(string value,Color color,bool bold){log.SelectionStart=log.TextLength;log.SelectionColor=color;using(var f=new Font("Segoe UI",bold?10:11,bold?FontStyle.Bold:FontStyle.Regular)){log.SelectionFont=f;log.AppendText(value);}}
  void Render(){heading.Text=current.Title;log.Clear();if(current.Messages.Count==0){AddText("Start a conversation\r\n\r\n",Ink,true);AddText("This is an early, locally trained model. Ask a question or just say hello. No internet connection is needed.\r\n",Muted,false);}else foreach(var m in current.Messages){AddText(m.Role=="user"?"YOU\r\n":"AI-MODEL\r\n",m.Role=="user"?Accent:Muted,true);AddText(m.Content+"\r\n\r\n",Ink,false);}log.SelectionStart=log.TextLength;log.ScrollToCaret();}
  void SetBusy(bool value){busy=value;send.Enabled=!value;stop.Enabled=value;add.Enabled=!value;remove.Enabled=!value;chats.Enabled=!value;status.Text=value?"Generating locally…":"Ready • Experimental model may give incorrect answers.";}
  async Task Submit(){
   if(busy||current==null||String.IsNullOrWhiteSpace(input.Text))return;
   string question=input.Text.Trim();input.Clear();var chat=current;chat.Messages.Add(new Message("user",question));
   if(chat.Messages.Count==1){chat.Title=question.Length>35?question.Substring(0,35)+"…":question;RefreshChats(chat);}
   var prompt=chat.Messages.Select(m=>new Message(m.Role,m.Content)).ToList();var answer=new Message("assistant","");chat.Messages.Add(answer);SetBusy(true);Render();
   cancellation=new CancellationTokenSource();var token=cancellation.Token;var progress=new Progress<string>(s=>{if(busy&&current==chat){answer.Content=s;Render();}});
   try{string result=await Task.Run(()=>model.Generate(prompt,s=>((IProgress<string>)progress).Report(s),token),token);answer.Content=String.IsNullOrWhiteSpace(result)?"[No response generated. Try a shorter question.]":result;}
   catch(OperationCanceledException){if(String.IsNullOrWhiteSpace(answer.Content))answer.Content="[Stopped]";}
   catch(Exception e){answer.Content="[Generation failed: "+e.Message+"]";}
   finally{cancellation.Dispose();cancellation=null;SetBusy(false);Render();SaveHistory();input.Focus();if(closing)Close();}
  }
 }
}