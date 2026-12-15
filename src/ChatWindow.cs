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
  static readonly Color Bg=Color.FromArgb(194,194,194),Side=Color.FromArgb(211,211,211),PanelColor=Color.FromArgb(222,222,222),Ink=Color.FromArgb(35,35,35),Muted=Color.FromArgb(92,92,92),Accent=Color.FromArgb(62,105,157),Edge=Color.FromArgb(145,145,145);
  readonly NativeModel model;
  readonly ListBox chats=new ListBox();readonly RichTextBox log=new RichTextBox();readonly TextBox input=new TextBox();
  readonly Button send,stop,add,remove,copy;readonly Label status,heading;
  readonly List<Chat> history;Chat current;CancellationTokenSource cancellation;bool busy,closing;
  readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Ai-model","chats.json");
  readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16777216};
  public ChatWindow(NativeModel model){
   this.model=model;Text="Ai-model";StartPosition=FormStartPosition.CenterScreen;Size=new Size(1080,740);MinimumSize=new Size(720,500);
   Font=new Font("Segoe UI",9);BackColor=Bg;ForeColor=Ink;AutoScaleMode=AutoScaleMode.Dpi;
   var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Margin=new Padding(0),Padding=new Padding(0),BackColor=Bg};
   shell.RowStyles.Add(new RowStyle(SizeType.Absolute,25));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,31));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,23));Controls.Add(shell);
   var menu=new MenuStrip{Dock=DockStyle.Fill,BackColor=PanelColor,ForeColor=Ink,Padding=new Padding(3,0,0,0),Margin=new Padding(0),RenderMode=ToolStripRenderMode.System};
   var file=new ToolStripMenuItem("File");var newItem=new ToolStripMenuItem("New chat");var deleteItem=new ToolStripMenuItem("Delete chat");var exitItem=new ToolStripMenuItem("Exit");
   newItem.ShortcutKeys=Keys.Control|Keys.N;file.DropDownItems.Add(newItem);file.DropDownItems.Add(deleteItem);file.DropDownItems.Add(new ToolStripSeparator());file.DropDownItems.Add(exitItem);
   var edit=new ToolStripMenuItem("Edit");var copyItem=new ToolStripMenuItem("Copy conversation");edit.DropDownItems.Add(copyItem);menu.Items.Add(file);menu.Items.Add(edit);MainMenuStrip=menu;shell.Controls.Add(menu,0,0);
   var toolbar=new FlowLayoutPanel{Dock=DockStyle.Fill,BackColor=Bg,Margin=new Padding(0),Padding=new Padding(5,2,0,1),WrapContents=false};
   add=MakeButton("New chat",PanelColor);add.Dock=DockStyle.None;add.Size=new Size(88,24);toolbar.Controls.Add(add);
   copy=MakeButton("Copy",PanelColor);copy.Dock=DockStyle.None;copy.Size=new Size(64,24);toolbar.Controls.Add(copy);
   remove=MakeButton("Delete",PanelColor);remove.Dock=DockStyle.None;remove.Size=new Size(64,24);toolbar.Controls.Add(remove);shell.Controls.Add(toolbar,0,1);
   var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,BackColor=Edge,Margin=new Padding(3,0,3,0),Padding=new Padding(1)};
   layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,224));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));shell.Controls.Add(layout,0,2);
   var sidebar=new TableLayoutPanel{Dock=DockStyle.Fill,BackColor=Side,Margin=new Padding(0,0,1,0),Padding=new Padding(0),RowCount=2,ColumnCount=1};
   sidebar.RowStyles.Add(new RowStyle(SizeType.Absolute,26));sidebar.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.Controls.Add(sidebar,0,0);
   sidebar.Controls.Add(TabHeader("Conversations"),0,0);
   chats.Dock=DockStyle.Fill;chats.Margin=new Padding(0);chats.BackColor=Side;chats.ForeColor=Ink;chats.BorderStyle=BorderStyle.None;chats.IntegralHeight=false;chats.Font=new Font("Segoe UI",9);chats.DrawMode=DrawMode.OwnerDrawFixed;chats.ItemHeight=24;
   chats.DrawItem+=(sender,e)=>{if(e.Index<0)return;bool selected=(e.State&DrawItemState.Selected)!=0;using(var brush=new SolidBrush(selected?Accent:(e.Index%2==0?Side:Color.FromArgb(205,205,205))))e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,chats.Items[e.Index].ToString(),chats.Font,new Rectangle(e.Bounds.X+9,e.Bounds.Y,e.Bounds.Width-15,e.Bounds.Height),selected?Color.White:Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);};
   sidebar.Controls.Add(chats,0,1);
   var main=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(0),Margin=new Padding(0),ColumnCount=1,RowCount=4,BackColor=Side};
   main.RowStyles.Add(new RowStyle(SizeType.Absolute,26));main.RowStyles.Add(new RowStyle(SizeType.Percent,100));main.RowStyles.Add(new RowStyle(SizeType.Absolute,88));main.RowStyles.Add(new RowStyle(SizeType.Absolute,33));layout.Controls.Add(main,1,0);
   heading=TabHeader("New chat");main.Controls.Add(heading,0,0);
   log.Dock=DockStyle.Fill;log.Margin=new Padding(7,7,7,3);log.BackColor=Color.FromArgb(239,239,239);log.ForeColor=Ink;log.BorderStyle=BorderStyle.FixedSingle;log.ReadOnly=true;log.DetectUrls=false;log.Font=new Font("Segoe UI",10);log.HideSelection=false;main.Controls.Add(log,0,1);
   input.Dock=DockStyle.Fill;input.Margin=new Padding(7,4,7,0);input.Multiline=true;input.AcceptsReturn=true;input.ScrollBars=ScrollBars.Vertical;input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=Color.FromArgb(250,250,250);input.ForeColor=Ink;input.Font=new Font("Segoe UI",10);input.MaxLength=4000;main.Controls.Add(input,0,2);
   var footer=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(7,2,7,4)};footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,75));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,85));main.Controls.Add(footer,0,3);
   stop=MakeButton("Stop",PanelColor);stop.Enabled=false;footer.Controls.Add(stop,1,0);send=MakeButton("Send",PanelColor);footer.Controls.Add(send,2,0);
   status=new Label{Text="Ready",ForeColor=Muted,BackColor=Bg,Dock=DockStyle.Fill,Margin=new Padding(0),Padding=new Padding(7,0,0,0),TextAlign=ContentAlignment.MiddleLeft};shell.Controls.Add(status,0,3);
   newItem.Click+=(sender,e)=>add.PerformClick();deleteItem.Click+=(sender,e)=>remove.PerformClick();copyItem.Click+=(sender,e)=>copy.PerformClick();exitItem.Click+=(sender,e)=>Close();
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
  Label TabHeader(string text){return new Label{Text=text,Dock=DockStyle.Fill,Margin=new Padding(0),Padding=new Padding(8,0,0,0),BackColor=Bg,ForeColor=Ink,BorderStyle=BorderStyle.FixedSingle,TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Segoe UI",9,FontStyle.Bold),AutoEllipsis=true};}
  Button MakeButton(string text,Color back){var b=new Button{Text=text,Dock=DockStyle.Fill,FlatStyle=FlatStyle.Standard,BackColor=back,ForeColor=Ink,UseVisualStyleBackColor=false,Font=new Font("Segoe UI",9),Margin=new Padding(0,0,4,0),TabStop=false};return b;}
  List<Chat> LoadHistory(){try{if(File.Exists(path)){var list=json.Deserialize<List<Chat>>(File.ReadAllText(path));if(list!=null)return list.Where(x=>x!=null&&x.Messages!=null&&x.Messages.All(m=>m!=null&&m.Content!=null)).ToList();}}catch(Exception){status.Text="Saved conversations could not be read; the original file was preserved.";try{File.Copy(path,path+".unreadable-"+DateTime.UtcNow.Ticks);}catch(Exception){}}return new List<Chat>();}
  void SaveHistory(){try{Directory.CreateDirectory(Path.GetDirectoryName(path));string tmp=path+".tmp";File.WriteAllText(tmp,json.Serialize(history));if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);}catch(Exception){status.Text="Could not save conversations.";}}
  void RefreshChats(Chat selected){chats.BeginUpdate();chats.Items.Clear();foreach(var c in history)chats.Items.Add(c);chats.EndUpdate();current=selected;chats.SelectedItem=selected;Render();}
  void AddText(string value,Color color,bool bold){log.SelectionStart=log.TextLength;log.SelectionColor=color;using(var f=new Font("Segoe UI",bold?10:11,bold?FontStyle.Bold:FontStyle.Regular)){log.SelectionFont=f;log.AppendText(value);}}
  void Render(){heading.Text=current.Title;log.Clear();if(current.Messages.Count==0){AddText("Start a conversation.\r\n",Muted,false);}else foreach(var m in current.Messages){AddText(m.Role=="user"?"You\r\n":"Ai-model\r\n",m.Role=="user"?Accent:Muted,true);AddText(m.Content+"\r\n\r\n",Ink,false);}log.SelectionStart=log.TextLength;log.ScrollToCaret();}
  void SetBusy(bool value){busy=value;send.Enabled=!value;stop.Enabled=value;add.Enabled=!value;remove.Enabled=!value;chats.Enabled=!value;status.Text=value?"Generating…":"Ready";}
  async Task Submit(){
   if(busy||current==null||String.IsNullOrWhiteSpace(input.Text))return;
   string question=input.Text.Trim();input.Clear();var chat=current;chat.Messages.Add(new Message("user",question));
   if(chat.Messages.Count==1){chat.Title=question.Length>35?question.Substring(0,35)+"…":question;RefreshChats(chat);}
   var prompt=chat.Messages.Select(m=>new Message(m.Role,m.Content)).ToList();var answer=new Message("assistant","");chat.Messages.Add(answer);SetBusy(true);Render();
   cancellation=new CancellationTokenSource();var token=cancellation.Token;var progress=new Progress<string>(s=>{if(busy&&current==chat){answer.Content=s;Render();}});
   try{string result=await Task.Run(()=>model.Generate(prompt,s=>((IProgress<string>)progress).Report(s),token),token);answer.Content=String.IsNullOrWhiteSpace(result)?"I couldn\u0027t generate a response. Try rephrasing.":result;}
   catch(OperationCanceledException){if(String.IsNullOrWhiteSpace(answer.Content))answer.Content="[Stopped]";}
   catch(Exception e){answer.Content="[Generation failed: "+e.Message+"]";}
   finally{cancellation.Dispose();cancellation=null;SetBusy(false);Render();SaveHistory();input.Focus();if(closing)Close();}
  }
 }
}