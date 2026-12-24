using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Reflection;
[assembly:AssemblyVersion("0.5.0.0")]

public sealed class AbilityPanel : Form {
    public class Grant { public int mask,speed; }
    public class Player : Grant {
        public int slot,uid,enabled;
        public string name,steam;
        public bool remember;
        public override string ToString(){return name+"  ·  "+steam;}
        public bool Same(Player p){return p!=null&&steam==p.steam&&uid==p.uid&&slot==p.slot;}
    }
    public class Reply { public string error,session; public Player[] rows; public int version; }
    readonly string home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CS2PlayerAbilities");
    readonly ComboBox players=new ComboBox(),preset=new ComboBox();
    readonly NumericUpDown speed=new NumericUpDown();
    readonly Label folder=new Label(),status=new Label(),summary=new Label(),hint=new Label();
    readonly CheckBox remember=new CheckBox();
    readonly CheckBox[] boxes=new CheckBox[16];
    readonly Panel editor=new Panel();
    readonly Button apply=new Button(),reload=new Button(),browse=new Button();
    readonly Timer timer=new Timer();
    readonly Dictionary<string,Grant> presets=new Dictionary<string,Grant>();
    readonly ToolTip tips=new ToolTip();
    string root,session;
    bool loading,busy,dirty;
    Player current;
    static readonly bool zh=(Environment.GetEnvironmentVariable("HARBOR_LANG")??System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)=="zh";
    static string L(string a,string b){return zh?a:b;}
    static readonly Color ink=Color.FromArgb(28,44,65),blue=Color.FromArgb(31,91,190),muted=Color.FromArgb(83,103,127);
    static readonly int[] bits={65536,4096,8192,64,1,2048,256,32,4,8,16,16384,2,512,1024,32768};
    static readonly string[] labels=L("第三人称|变色轮廓|敌人框与血条|敌人轮廓|普通自瞄|持续锁头|自动扳机 *|后坐力抑制|自动连跳|地面加速|空中加速|边缘跳|防闪光|方向与距离|烟中轮廓|人物旋转 *",
        "Third person|Visibility colors|Health bars|Outlines|Aim assist|Head lock|Auto trigger *|Recoil control|Auto hop|Ground speed|Air acceleration|Edge jump|Flash protection|Enemy bearings|Smoke outlines|Spin *").Split('|');
    T Put<T>(Control parent,T c,int x,int y,int w,int h,string title) where T:Control{
        c.SetBounds(x,y,w,h);c.Text=title;c.ForeColor=ink;
        var label=c as Label;
        if(label!=null){label.AutoEllipsis=true;label.TextAlign=ContentAlignment.MiddleLeft;label.UseMnemonic=false;}
        parent.Controls.Add(c);return c;
    }
    Button Btn(Control parent,Button b,int x,int y,int w,string title,Action fn){
        Put(parent,b,x,y,w,34,title);
        b.BackColor=Color.White;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(194,207,222);
        b.Cursor=Cursors.Hand;b.Click+=(s,e)=>fn();return b;
    }
    void Note(string text,bool error){
        status.ForeColor=error?Color.Firebrick:blue;status.Text=text;tips.SetToolTip(status,text);
    }
    public AbilityPanel(string path){
        SuspendLayout();
        Font=new Font(zh?"Microsoft YaHei UI":"Segoe UI",10);
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        Text="PlayerAbilities  0.5.0";ClientSize=new Size(880,612);
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;StartPosition=FormStartPosition.CenterScreen;
        BackColor=Color.FromArgb(242,246,251);
        var title=Put(this,new Label(),24,12,382,44,L("个人技能管理","Player abilities"));
        title.Font=new Font(Font.FontFamily,18,FontStyle.Bold);
        Put(this,status,410,15,446,38,"");
        Put(this,folder,24,61,695,34,"");folder.ForeColor=muted;
        Btn(this,browse,728,61,128,L("选择插件","Locate plugin"),Choose);
        players.DropDownStyle=ComboBoxStyle.DropDownList;
        Put(this,players,24,112,518,32,"");
        Btn(this,reload,552,108,104,L("刷新名单","Refresh"),async()=>{if(Discard()){dirty=false;await Sync(false);}});
        Put(this,summary,670,108,190,34,"");
        Put(this,editor,24,160,832,384,"");editor.BackColor=Color.White;
        var groups=L("视角与轮廓|瞄准与射击|移动|其他","View|Aim and fire|Movement|Other").Split('|');
        for(int i=0;i<16;i++){
            int x=20+(i/4)*201;
            if(i%4==0){
                var g=Put(editor,new Label(),x,14,192,28,groups[i/4]);
                g.Font=new Font(Font,FontStyle.Bold);g.ForeColor=blue;
            }
            boxes[i]=Put(editor,new CheckBox(),x,48+i%4*35,196,30,labels[i]);
            boxes[i].CheckedChanged+=(s,e)=>Changed();
        }
        Btn(editor,new Button(),20,198,94,L("全选","Select all"),()=>Mask(130943));
        Btn(editor,new Button(),122,198,94,L("清空","Clear"),()=>Mask(0));
        Put(editor,new Label(),238,198,116,34,L("地面速度 %","Speed %"));
        speed.Minimum=110;speed.Maximum=200;speed.Value=150;
        Put(editor,speed,352,202,82,30,"150");speed.ValueChanged+=(s,e)=>Changed();
        Put(editor,remember,464,198,348,34,L("记住授权（跨地图、重连保留）","Remember across maps and reconnects"));
        remember.CheckedChanged+=(s,e)=>Changed();
        Put(editor,preset,20,258,298,32,"");preset.MaxLength=40;
        Btn(editor,new Button(),332,254,112,L("载入预设","Load preset"),LoadPreset);
        Btn(editor,new Button(),454,254,112,L("保存预设","Save preset"),SavePreset);
        Btn(editor,new Button(),576,254,112,L("删除预设","Delete"),RemovePreset);
        Put(editor,hint,20,300,790,34,"");hint.ForeColor=muted;
        Put(editor,new Label(),20,335,796,34,L("橙色表示玩家已暂停。* 为实验项。重新应用将恢复所选技能，取消记忆会删除原有长期授权。","Orange = paused. * Experimental. Applying resumes selected skills. Unchecking Remember erases saved access.")).ForeColor=muted;
        Put(this,new Label(),24,558,619,36,L("只连接本机服务端   ·   玩家可用 !hvh 暂停技能，!hvhcam 切换视角","Local server only   ·   !hvh for skills, !hvhcam for camera")).ForeColor=muted;
        Btn(this,apply,654,558,202,L("应用到玩家","Apply to player"),async()=>await Sync(true));
        apply.BackColor=blue;apply.ForeColor=Color.White;
        players.SelectedIndexChanged+=(s,e)=>{
            if(loading)return;
            if(!Discard()){loading=true;players.SelectedItem=current;loading=false;return;}
            ShowPlayer(players.SelectedItem as Player);
        };
        FormClosing+=(s,e)=>{if(busy&&sending||!Discard())e.Cancel=true;};
        SetOnline(false);
        timer.Interval=5000;timer.Tick+=async(s,e)=>{if(ActiveForm==this&&!busy&&!players.DroppedDown&&!dirty&&!speed.Focused)await Sync(false);};
        Shown+=async(s,e)=>{
            try{
                Directory.CreateDirectory(home);
                string file=Path.Combine(home,"presets.json");
                if(File.Exists(file)){
                    var map=new JavaScriptSerializer().Deserialize<Dictionary<string,Grant>>(File.ReadAllText(file));
                    foreach(var pair in map)if(pair.Value!=null&&pair.Value.speed>=110&&pair.Value.speed<=200&&(pair.Value.mask&~130943)==0)presets[pair.Key]=pair.Value;
                }
                Names("");
            }catch{MessageBox.Show(L("未能读取本地预设","Could not read presets"));}
            string last=Path.Combine(home,"folder.txt");
            if(String.IsNullOrEmpty(path)&&File.Exists(last))try{path=File.ReadAllText(last);}catch{}
            if(String.IsNullOrEmpty(path)){
                string local=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"Cosmetics\Server\game\csgo\addons\counterstrikesharp\plugins\PlayerAbilities");
                path=Valid(local)?local:AppDomain.CurrentDomain.BaseDirectory;
            }
            if(Valid(path)){SetFolder(path);await Sync(false);}
            else Note(L("请选择服务端的 PlayerAbilities.dll","Select the server's PlayerAbilities.dll"),false);
        };
        ResumeLayout(false);
    }
    bool sending;
    bool Ask(string text){return MessageBox.Show(this,text,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
    bool Discard(){return !dirty||Ask(L("放弃未应用的修改？","Discard unapplied changes?"));}
    static bool Valid(string dir){return !String.IsNullOrEmpty(dir)&&File.Exists(Path.Combine(dir,"PlayerAbilities.dll"));}
    void SetFolder(string dir){
        root=dir;folder.Text=dir;tips.SetToolTip(folder,dir);session=null;
        loading=true;players.Items.Clear();loading=false;ShowPlayer(null);
        timer.Start();
    }
    async void Choose(){
        if(!Discard())return;
        using(var d=new OpenFileDialog{Filter="PlayerAbilities.dll|PlayerAbilities.dll",Title=L("选择已安装的服务端插件","Select installed server plugin")}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            string path=Path.GetDirectoryName(d.FileName);
            if(!Valid(path))return;
            SetFolder(path);
            try{File.WriteAllText(Path.Combine(home,"folder.txt"),path);}catch{MessageBox.Show(L("无法记住目录","Cannot save folder"));}
            await Sync(false);
        }
    }
    void Names(string name){
        preset.Items.Clear();preset.Items.AddRange(presets.Keys.OrderBy(x=>x).ToArray());preset.Text=name;
    }
    void LoadPreset(){
        Grant g;if(!presets.TryGetValue(preset.Text.Trim(),out g)){Note(L("请选择已保存的预设","Choose a saved preset"),true);return;}
        Mask(g.mask);speed.Value=g.speed;Changed();
    }
    void SavePreset(){EditPreset(false);}
    void RemovePreset(){EditPreset(true);}
    void EditPreset(bool remove){
        string n=preset.Text.Trim();
        if(n.Length==0||n.Length>40||remove&&!presets.ContainsKey(n)){Note(L("请输入或选择预设名称","Type or select a preset name"),true);return;}
        if(presets.ContainsKey(n)&&!Ask((remove?L("删除预设 ","Delete preset "):L("覆盖预设 ","Overwrite preset "))+n+"?"))return;
        var next=new Dictionary<string,Grant>(presets);
        if(remove)next.Remove(n);else next[n]=new Grant{mask=Selection(),speed=(int)speed.Value};
        try{
            string file=Path.Combine(home,"presets.json");
            File.WriteAllText(file+".tmp",new JavaScriptSerializer().Serialize(next));
            if(File.Exists(file))File.Replace(file+".tmp",file,null);else File.Move(file+".tmp",file);
            if(remove)presets.Remove(n);else presets[n]=next[n];
            Names(remove?"":n);Note(L("本机预设已更新","Local presets updated"),false);
        }catch{Note(L("无法保存预设","Cannot write presets"),true);}
    }
    int Selection(){int m=0;for(int i=0;i<bits.Length;i++)if(boxes[i].Checked)m|=bits[i];return m;}
    void Mask(int mask){for(int i=0;i<bits.Length;i++)boxes[i].Checked=(mask&bits[i])!=0;}
    void Changed(){
        if(loading||current==null)return;
        dirty=Selection()!=current.mask||speed.Value!=current.speed||remember.Checked!=current.remember;
        Count();
    }
    void Count(){
        summary.Text=L("已选 ","Selected ")+boxes.Count(c=>c.Checked)+" / 16"+(dirty?L("  · 未应用","  · Edited"):"");
        hint.Text=current==null?"":L("服务器当前授权 ","Granted ")+bits.Count(i=>(current.mask&i)!=0)+L(" 项    实际开启 ","    Active ")+bits.Count(i=>(current.enabled&i)!=0)+L(" 项    清空后应用可撤销全部授权。","    Clear and apply to revoke all.");
    }
    void ShowPlayer(Player p){
        loading=true;current=p;dirty=false;
        Mask(p==null?0:p.mask);speed.Value=p==null?150:p.speed;remember.Checked=p!=null&&p.remember;
        for(int i=0;i<bits.Length;i++)boxes[i].ForeColor=p!=null&&((p.mask&~p.enabled)&bits[i])!=0?Color.DarkOrange:ink;
        loading=false;Count();SetOnline(p!=null);
    }
    void SetOnline(bool ok){apply.Enabled=editor.Enabled=ok&&!busy;players.Enabled=!busy&&players.Items.Count>0;}
    static Reply Exchange(string dir,string token,Player p,int mask,int rate,bool keep){
        var json=new JavaScriptSerializer();
        var id=Guid.NewGuid().ToString("N");
        string path=Path.Combine(dir,"panel-request.json"),tmp=path+"."+id+".tmp",reply=Path.Combine(dir,"reply-"+id+".json");
        object change=p==null?null:(object)new {p.steam,p.uid,p.slot,mask,speed=rate,remember=keep&&mask!=0,version=4};
        long expires=(DateTime.UtcNow.Ticks-621355968000000000L)/10000+4000;
        try{
            if(File.Exists(path)&&File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddSeconds(-10))File.Delete(path);
            File.WriteAllText(tmp,json.Serialize(new {key=id,expires,session=token,change}));
            File.Move(tmp,path);
            for(int i=0;i<46;i++){
                System.Threading.Thread.Sleep(100);
                if(File.Exists(reply))return json.Deserialize<Reply>(File.ReadAllText(reply));
            }
            return null;
        }finally{
            try{
                if(File.Exists(tmp))File.Delete(tmp);
                if(File.Exists(reply))File.Delete(reply);
                if(File.Exists(path)&&File.ReadAllText(path).Contains(id))File.Delete(path);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    async Task Sync(bool write){
        if(busy||!Valid(root)){if(!busy){SetOnline(false);Note(L("请先选择插件 DLL","Select the plugin DLL"),true);}return;}
        var old=current;
        int mask=Selection(),rate=(int)speed.Value;bool keep=remember.Checked;
        if(write&&(old==null||!Ask(old+"\n"+(mask==0?L("撤销全部技能和记忆？","Revoke all abilities and saved access?"):
            L("应用 ","Apply ")+boxes.Count(c=>c.Checked)+L(" 项技能"," abilities")+
            (keep?L("并长期保存？"," and remember?"):L("，仅本次连接有效，并清除原有记忆？"," for this connection and erase previous saved access?"))))))return;
        if(busy||old!=current)return;
        busy=true;sending=write;reload.Enabled=browse.Enabled=false;
        if(write){SetOnline(false);Note(L("正在应用…","Applying…"),false);}
        else if(old==null)Note(L("正在连接本机插件…","Connecting…"),false);
        bool ok=false;
        try{
            Reply r=await Task.Run(()=>Exchange(root,session,write?old:null,mask,rate,keep));
            if(IsDisposed)return;
            if(r==null||r.error!=null||r.rows==null||r.version!=4||String.IsNullOrEmpty(r.session)){
                timer.Interval=15000;
                Note(r!=null&&r.error!=null?r.error:L("未收到回执，请检查服务端和插件 0.5.0","No reply. Check server and plugin 0.5.0"),true);return;
            }
            if(!write&&(dirty||players.DroppedDown||old!=current)){ok=current!=null;return;}
            timer.Interval=5000;
            session=r.session;
            var selected=r.rows.FirstOrDefault(v=>v.Same(old))??(old==null?r.rows.FirstOrDefault():null);
            loading=true;players.BeginUpdate();players.Items.Clear();players.Items.AddRange(r.rows);players.SelectedItem=selected;players.EndUpdate();loading=false;
            ShowPlayer(selected);ok=selected!=null;
            bool confirmed=write&&ok&&selected.mask==mask&&selected.remember==(mask!=0&&keep)&&(mask==0||selected.speed==rate);
            Note(write?(confirmed?L("已应用并回读确认","Applied and verified"):L("请核对玩家与授权","Check player and grants")):
                L("已连接   ·   在线玩家 ","Connected   ·   Players ")+r.rows.Length,write&&!confirmed);
        }catch(Exception){Note(L("通信失败，请检查插件目录权限或刷新","Check folder permissions and refresh"),true);}
        finally{
            busy=sending=false;
            if(!IsDisposed){reload.Enabled=browse.Enabled=true;SetOnline(ok);}
        }
    }
    [STAThread] static void Main(string[] args){
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using(var guard=new System.Threading.Mutex(true,@"Local\CS2PlayerAbilitiesPanel",out first)){
            if(!first){MessageBox.Show(L("技能面板已打开，请切换到已有窗口。","The ability manager is already open."));return;}
            Application.Run(new AbilityPanel(args.Length==1?args[0]:null));
        }
    }
}
