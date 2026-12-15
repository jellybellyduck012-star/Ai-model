"""Original transformer training; PyTorch is a training-only dependency.
Train from the weights already committed to this repository or from random initialization.
"""
import argparse, hashlib, json, math, random, re, struct
from pathlib import Path
import torch
from torch import nn
from torch.nn import functional as F

ROOT = Path(__file__).resolve().parents[1]

class Tokenizer:
    def __init__(self, merges):
        self.merges = [tuple(m) for m in merges]
        self.ranks = {m: i for i, m in enumerate(self.merges)}
        self.pieces = {i + 7: bytes([i]) for i in range(256)}
        for i, (a, b) in enumerate(self.merges, 263):
            self.pieces[i] = self.pieces[a] + self.pieces[b]
    def encode(self, text):
        result = []
        for part in re.findall(r'\s+|\w+|[^\w\s]+', text):
            ids = [b+7 for b in part.encode('utf-8')]
            while len(ids)>1:
                pairs = [(self.ranks[(a,b)],a,b) for a,b in zip(ids,ids[1:]) if (a,b) in self.ranks]
                if not pairs: break
                rank,a,b = min(pairs); new=[]; i=0
                while i<len(ids):
                    if i+1<len(ids) and (ids[i],ids[i+1])==(a,b): new.append(263+rank); i+=2
                    else: new.append(ids[i]); i+=1
                ids=new
            result.extend(ids)
        return result
    def decode(self, ids):
        return b''.join(self.pieces[i] for i in ids if i in self.pieces).decode('utf-8',errors='replace')

class RMSNorm(nn.Module):
    def __init__(self,d):
        super().__init__(); self.weight=nn.Parameter(torch.ones(d))
    def forward(self,x):
        return x*torch.rsqrt(x.float().square().mean(-1,keepdim=True)+1e-6).to(x.dtype)*self.weight

class Attention(nn.Module):
    def __init__(self,c):
        super().__init__();d=c['dim'];self.h=c['heads'];self.hd=d//self.h
        self.qkv=nn.Linear(d,3*d,bias=False);self.out=nn.Linear(d,d,bias=False);self.dropout=c.get('dropout',0)
        theta=torch.outer(torch.arange(c['context']).float(),10000**(-torch.arange(0,self.hd,2).float()/self.hd))
        self.register_buffer('cos',theta.cos(),persistent=False);self.register_buffer('sin',theta.sin(),persistent=False)
    def rotate(self,x):
        a,b=x[...,::2],x[...,1::2];c=self.cos[:x.shape[-2]].to(x.dtype);s=self.sin[:x.shape[-2]].to(x.dtype)
        return torch.stack((a*c-b*s,a*s+b*c),dim=-1).flatten(-2)
    def forward(self,x):
        b,t,d=x.shape
        q,k,v=[z.reshape(b,t,self.h,self.hd).transpose(1,2) for z in self.qkv(x).chunk(3,dim=-1)]
        y=F.scaled_dot_product_attention(self.rotate(q),self.rotate(k),v,is_causal=True,dropout_p=self.dropout if self.training else 0.)
        return self.out(y.transpose(1,2).contiguous().view(b,t,d))

class Block(nn.Module):
    def __init__(self,c):
        super().__init__();d=c['dim'];h=math.ceil((8*d/3)/64)*64
        self.n1=RMSNorm(d);self.n2=RMSNorm(d);self.attn=Attention(c)
        self.gate=nn.Linear(d,h,bias=False);self.up=nn.Linear(d,h,bias=False);self.down=nn.Linear(h,d,bias=False)
        self.drop=nn.Dropout(c.get('dropout',0))
    def forward(self,x):
        x=x+self.drop(self.attn(self.n1(x)));z=self.n2(x)
        return x+self.drop(self.down(F.silu(self.gate(z))*self.up(z)))

class Transformer(nn.Module):
    def __init__(self,c):
        super().__init__();self.config=c;d=c['dim']
        self.embed=nn.Embedding(c['vocab_size'],d);self.blocks=nn.ModuleList(Block(c) for _ in range(c['layers']));self.norm=RMSNorm(d)
        self.apply(lambda m:nn.init.normal_(m.weight,std=.02) if isinstance(m,(nn.Linear,nn.Embedding)) else None)
    def forward(self,ids):
        x=self.embed(ids)
        for block in self.blocks:x=block(x)
        return F.linear(self.norm(x),self.embed.weight)

def load_bundle(folder,device):
    meta=json.loads((folder/'config.json').read_text())
    blob=b''.join(p.read_bytes() for p in sorted(folder.glob('weights-*.bin')))
    if hashlib.sha256(blob).hexdigest()!=meta['sha256']:raise ValueError('Model checksum mismatch')
    raw=torch.frombuffer(bytearray(blob),dtype=torch.float32)
    m=Transformer(meta['config'])
    state=m.state_dict()
    for name,offset,n in meta['layout']:
        if state[name].numel()!=n:raise ValueError('Invalid tensor layout: '+name)
        state[name]=raw[offset:offset+n].reshape(state[name].shape).clone()
    m.load_state_dict(state,strict=True)
    return m.to(device),meta

def export(model,merges,out):
    out.mkdir(parents=True,exist_ok=True)
    layout=[];raw=bytearray();offset=0
    for key,t in model.state_dict().items():
        a=t.detach().cpu().contiguous().float().numpy().astype('<f4',copy=False)
        layout.append([key,offset,a.size]);offset+=a.size;raw.extend(a.tobytes())
    for p in out.glob('weights-*.bin'):p.unlink()
    for i,at in enumerate(range(0,len(raw),450000)):
        (out/f'weights-{i:02d}.bin').write_bytes(raw[at:at+450000])
    (out/'config.json').write_text(json.dumps(dict(config=model.config,merges=merges,layout=layout,sha256=hashlib.sha256(raw).hexdigest()),indent=2)+'\n')
    print('Exported',offset,'parameters to',out,flush=True)

def dataset(path,tok,context,mode):
    rows=[]
    for line in Path(path).read_text(encoding='utf-8').splitlines():
        if not line.strip():continue
        r=json.loads(line);ids=[1];mask=[False]
        if mode=='pretrain':
            if not r.get('text'):continue
            body=tok.encode(r['text']);ids += body+[2];mask += [True]*(len(body)+1)
        else:
            if not r.get('messages'):continue
            for m in r['messages']:
                role={'system':3,'user':4,'assistant':5}[m['role']];body=tok.encode(m['content'])
                ids += [role]+body+[6];mask += [False]+[role==5]*(len(body)+1)
        for start in range(0,len(ids)-1,context):
            seq=ids[start:start+context+1];y=[t if yes else -100 for t,yes in zip(seq[1:],mask[start+1:start+len(seq)])]
            if not any(t!=-100 for t in y):continue
            pad=context-len(y);rows.append((seq[:-1]+[0]*pad,y+[-100]*pad))
    if not rows:raise ValueError('No usable examples in '+str(path))
    return rows

def main():
    p=argparse.ArgumentParser();p.add_argument('--data',required=True);p.add_argument('--validation');p.add_argument('--mode',choices=['pretrain','chat'],default='chat')
    p.add_argument('--steps',type=int,default=1000);p.add_argument('--batch',type=int,default=8);p.add_argument('--lr',type=float,default=2e-4);p.add_argument('--seed',type=int,default=42)
    p.add_argument('--model',type=Path,default=ROOT/'model');p.add_argument('--out',type=Path,default=ROOT/'training'/'exported');p.add_argument('--checkpoint',type=Path,default=ROOT/'training'/'checkpoint.pt')
    p.add_argument('--resume',action='store_true');p.add_argument('--fresh',action='store_true');p.add_argument('--device',default='auto')
    p.add_argument('--dim',type=int);p.add_argument('--layers',type=int);p.add_argument('--heads',type=int);p.add_argument('--context',type=int)
    a=p.parse_args()
    if a.steps<1 or a.batch<1 or a.lr<=0:p.error('Invalid training counts')
    if a.out.resolve()==a.model.resolve():p.error('Export to a different folder to preserve original weights')
    if a.fresh and a.resume:p.error('Choose --fresh or --resume')
    if not a.fresh and any(x is not None for x in (a.dim,a.layers,a.heads,a.context)):p.error('New architecture requires --fresh')
    device='cuda' if a.device=='auto' and torch.cuda.is_available() else 'cpu' if a.device=='auto' else a.device
    torch.manual_seed(a.seed);rng=random.Random(a.seed)
    if device=='cpu':torch.set_num_threads(min(8,torch.get_num_threads()))
    m,meta=load_bundle(a.model,device);tok=Tokenizer(meta['merges'])
    if a.fresh:
        c=dict(meta['config'])
        for key in ('dim','layers','heads','context'):
            if getattr(a,key) is not None:c[key]=getattr(a,key)
        if min(c['dim'],c['layers'],c['heads'],c['context'])<1 or c['dim']%c['heads'] or (c['dim']//c['heads'])%2:p.error('Invalid architecture')
        m=Transformer(c).to(device)
    opt=torch.optim.AdamW(m.parameters(),lr=a.lr,betas=(.9,.95));start=0
    fingerprint=hashlib.sha256(json.dumps(meta['merges'],separators=(',',':')).encode()).hexdigest()
    if a.resume:
        ck=torch.load(a.checkpoint,map_location='cpu',weights_only=True)
        if ck['tokenizer']!=fingerprint or ck['mode']!=a.mode:raise ValueError('Resume data format mismatch')
        m=Transformer(ck['config']).to(device);m.load_state_dict(ck['model']);opt=torch.optim.AdamW(m.parameters(),lr=a.lr);opt.load_state_dict(ck['optimizer'])
        start=ck['step'];rng.setstate(ck['rng']);torch.set_rng_state(ck['torch_rng'])
    if a.steps<=start:p.error('--steps is the total target, not additional steps')
    rows=dataset(a.data,tok,m.config['context'],a.mode);val=dataset(a.validation,tok,m.config['context'],a.mode) if a.validation else None
    def loss(batch):
        x,y=[torch.tensor(v,dtype=torch.long,device=device) for v in zip(*batch)]
        return F.cross_entropy(m(x).flatten(0,1),y.flatten(),ignore_index=-100,reduction='sum'),int((y!=-100).sum())
    for step in range(start+1,a.steps+1):
        m.train();opt.zero_grad(set_to_none=True);l,n=loss(rng.choices(rows,k=a.batch));l=l/n
        if not torch.isfinite(l):raise RuntimeError('Nonfinite loss')
        l.backward();torch.nn.utils.clip_grad_norm_(m.parameters(),1.0);opt.step()
        if step==1 or step%25==0 or step==a.steps:print(f'{step}: train loss {l.item():.4f}',flush=True)
        if step%100==0 or step==a.steps:
            if val:
                m.eval();total=count=0
                with torch.no_grad():
                    for i in range(0,len(val),a.batch):
                        l,n=loss(val[i:i+a.batch]);total+=l.item();count+=n
                print(f'validation loss {total/count:.4f}',flush=True)
            a.checkpoint.parent.mkdir(parents=True,exist_ok=True);tmp=a.checkpoint.with_suffix('.tmp')
            torch.save(dict(config=m.config,model=m.state_dict(),optimizer=opt.state_dict(),step=step,tokenizer=fingerprint,mode=a.mode,rng=rng.getstate(),torch_rng=torch.get_rng_state()),tmp);tmp.replace(a.checkpoint)
    export(m,meta['merges'],a.out)

if __name__=='__main__':main()
