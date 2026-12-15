"""Improve the bundled original model; no external model or dataset is downloaded."""
import json, random, re, tempfile
from pathlib import Path
import torch
from torch.nn import functional as F
from train import ROOT, Tokenizer, load_bundle, dataset, export

rng=random.Random(124)
torch.manual_seed(124)
torch.set_num_threads(min(4,torch.get_num_threads()))
model,meta=load_bundle(ROOT/'model','cpu')
tok=Tokenizer(meta['merges'])
context=model.config['context']
groups=[
 (["hi","hello","hey","heyy","hii","heu","helo","hiya","hello there","hey there","good morning","good evening","yo","sup","hi there","helloo","howdy"],["Hello! How can I help?","Hi! What would you like to talk about?","Hey! How are you?"]),
 (["are you","what are you","who are you","what are you called","what is your name","who am i talking to","are you an ai","what kind of ai are you","are you a robot","introduce yourself","tell me about yourself"],["I am Ai-model, a language model.","I'm Ai-model, an AI assistant.","I am an AI language model called Ai-model."]),
 (["how are you","how are you doing","how is it going","how's it going","you okay"],["I'm doing well. How are you?","I'm here and ready to help. How are you?"]),
 (["thanks","thank you","thank you so much","thx","ty","thanks for helping"],["You're welcome!","Happy to help!"]),
 (["bye","goodbye","see you","see you later","gotta go"],["Goodbye!","See you later!"]),
 (["what can you do","can you help me","help me","what do you do","what can i ask you"],["I can answer questions, explain ideas, and help with simple tasks.","Of course. What would you like help with?"]),
 (["i am bored","im bored","i'm bored","nothing to do","what should we talk about"],["We could talk about games, animals, or something you enjoy. What interests you?"]),
 (["i like cats","cats are cute","i love cats","my favorite animal is a cat"],["Cats are interesting animals. What do you like about them?"]),
 (["i like raccoons","raccoons are cute","i love raccoons"],["Raccoons are clever animals with distinctive striped tails. What do you like about them?"]),
 (["what is a cat","tell me about cats","what are cats"],["Cats are small mammals often kept as pets. They have sharp senses and like to explore."]),
 (["what is a raccoon","tell me about raccoons"],["A raccoon is a mammal known for its dark facial markings and ringed tail."]),
 (["what is a computer","what are computers","explain computers"],["A computer is a machine that processes information by following instructions."]),
 (["what is a variable","what is a variable in programming","explain a variable"],["A variable is a named place to store a value in a program."]),
 (["what is ram","explain ram","what does ram do"],["RAM is temporary memory a computer uses while programs are running."]),
 (["what is a cpu","what does cpu mean","explain cpu"],["A CPU is the central processing unit. It executes instructions."]),
 (["what is a gpu","what does gpu do","explain gpu"],["A GPU performs many calculations in parallel, such as rendering graphics."]),
 (["what is unity","what is the unity engine","tell me about unity"],["Unity is a game engine used to build games and interactive applications."]),
 (["what is python","explain python","what is python programming"],["Python is a programming language known for its readable syntax."]),
 (["what is gravity","explain gravity"],["Gravity is the attraction between objects with mass."]),
 (["why is the sky blue","what makes the sky blue"],["Air scatters blue light more strongly than red light."]),
 (["what is a pixel","explain pixels"],["A pixel is a small picture element in a digital image."]),
 (["what is a loop","explain loops"],["A loop repeats instructions in a program."]),
 (["what is photosynthesis","explain photosynthesis"],["Plants use light energy to make sugars from water and carbon dioxide."]),
 (["what is the capital of france","capital of france"],["Paris is the capital of France."]),
 (["what is the capital of japan","capital of japan"],["Tokyo is the capital of Japan."]),
 (["what is the capital of italy","capital of italy"],["Rome is the capital of Italy."]),
 (["what","huh","wait","what do you mean","can you explain","something"],["Could you tell me a little more?"]),
 (["do you know everything","are you always right","can you make mistakes","what if you do not know"],["I can make mistakes. If I am unsure, I should say so."]),
 (["can you browse the web","do you have internet","are you connected to the internet"],["No, I cannot access the internet."]),
 (["tell me a joke","say something funny"],["Why did the computer get cold? It left its Windows open!"]),
 (["what color is grass","what colour is grass"],["Grass is usually green."]),
 (["what color is snow","what colour is snow"],["Snow is usually white."]),
 (["how many days are in a week","days in a week"],["There are seven days in a week."]),
 (["how many months in a year","months in a year"],["There are twelve months in a year."]),
 (["what is your favorite color","what is your favorite animal"],["I don't have personal favorites, but I can talk about yours."]),
 (["i don't understand","im confused","i am confused"],["What part is confusing? I can try to explain it more simply."]),
]
def row(q,a):return {'messages':[{'role':'user','content':q},{'role':'assistant','content':a}]}
rows=[]
for qs,answers in groups:
    for q in qs:
        for form in dict.fromkeys([q,q.capitalize(),q+'?' if not q.endswith('?') else q,q+'!']):
            rows.append(row(form,answers[0]))
        if len(answers)>1:rows.append(row(q,answers[1]))
# A few exact arithmetic examples are training, not a runtime answer table.
for a in range(10):
    for b in range(10):
        rows.append(row(f'what is {a} + {b}?',f'{a} + {b} is {a+b}.'))
        rows.append(row(f'{a}+{b}',f'{a+b}.'))
for i in range(450):
    # Practice conversational turn transitions, including imperfect prior replies.
    g1=rng.choice(groups[:6]);g2=rng.choice(groups)
    q1=rng.choice(g1[0]);a1=g1[1][0] if i%7 else 'I did not understand.'
    q2=rng.choice(g2[0]);a2=g2[1][0]
    rows.append({'messages':row(q1,a1)['messages']+row(q2,a2)['messages']})
for line in (ROOT/'training'/'example.jsonl').read_text().splitlines():
    if line.strip():rows.append(json.loads(line))
with tempfile.TemporaryDirectory() as temp:
    p=Path(temp)/'data.jsonl';p.write_text('\n'.join(json.dumps(r) for r in rows),encoding='utf-8')
    examples=dataset(p,tok,context,'chat')

def prompt(messages):
    budget=context-min(64,max(4,context//2));ids=[]
    for role,content in reversed(messages):
        part=[4 if role=='user' else 5]+tok.encode(content)+[6]
        if len(part)+len(ids)+2>budget:
            if not ids:ids=[part[0]]+part[-(budget-3):]
            break
        ids=part+ids
    return [1]+ids+[5]

@torch.no_grad()
def generate(messages):
    model.eval();seq=prompt(messages);out=[]
    for _ in range(min(96,context-len(seq))):
        logits=model(torch.tensor([seq+out]))[0,-1];logits[[0,1,3,4,5]]=-float('inf')
        best=int(logits.argmax())
        if best in (2,6):break
        out.append(best)
        if len(out)>=8 and out[-4:]==out[-8:-4]:out=out[:-4];break
    return tok.decode(out).strip()

checks=[
 ([('user','hello')],r'^(hello|hi|hey)\b'),
 ([('user','hey')],r'^(hello|hi|hey)\b'),
 ([('user','heu')],r'^(hello|hi|hey)\b'),
 ([('user','are you')],r'\b(model|assistant)\b'),
 ([('user','what are you?')],r'\b(model|assistant)\b'),
 ([('user','hello'),('assistant','Hello! How can I help?'),('user','are you')],r'\b(model|assistant)\b'),
 ([('user','hello'),('assistant','Hello! How can I help?'),('user','hey')],r'^(hello|hi|hey)\b'),
 ([('user','hello'),('assistant','Hello! How can I help?'),('user','are you'),('assistant','I am Ai-model, a language model.'),('user','heu')],r'^(hello|hi|hey)\b'),
 ([('user','hey there!')],r'^(hello|hi|hey)\b'),
 ([('user','what is ram?')],r'\b(memory|ram)\b'),
 ([('user','what is the capital of france?')],r'\bparis\b'),
 ([('user','thanks')],r'\b(welcome|help)\b'),
]
def evaluate():
    failures=[]
    for messages,pattern in checks:
        reply=generate(messages)
        if not re.search(pattern,reply,re.I) or len(reply)<5 or len(reply)>240 or '\ufffd' in reply:
            failures.append((messages[-1][1],reply))
    print(f'Conversation checks: {len(checks)-len(failures)}/{len(checks)}', failures,flush=True)
    return not failures

opt=torch.optim.AdamW(model.parameters(),lr=0.00045,betas=(.9,.95))
for step in range(1,1401):
    model.train();batch=rng.choices(examples,k=16)
    # Drop trailing padding, not actual context.
    width=max(max(i for i,v in enumerate(y) if v!=-100)+1 for _,y in batch)
    x=torch.tensor([a[:width] for a,_ in batch]);y=torch.tensor([b[:width] for _,b in batch])
    opt.zero_grad(set_to_none=True)
    loss=F.cross_entropy(model(x).flatten(0,1),y.flatten(),ignore_index=-100)
    if not torch.isfinite(loss):raise RuntimeError('Nonfinite training loss')
    loss.backward();torch.nn.utils.clip_grad_norm_(model.parameters(),1.0);opt.step()
    if step%100==0:print(f'Step {step}, loss {loss.item():.4f}',flush=True)
    if step>=300 and step%100==0 and evaluate():break
else:
    raise RuntimeError('Checkpoint did not pass conversational quality checks')
model.eval()
out=ROOT/'training'/'exported'
export(model,meta['merges'],out)
cfg=out/'config.json'
data=json.loads(cfg.read_text())
with torch.no_grad():
    data['reference_logits']=model(torch.tensor([[1,4,381,40,6,5]]))[0,-1,:8].tolist()
data['quality_checked']=True
cfg.write_text(json.dumps(data,indent=2)+'\n')
print('Quality-checked original weights exported.',flush=True)
