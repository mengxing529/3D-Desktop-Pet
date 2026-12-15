"""One offline Qwen2.5 request. Read explicit conversation only, release VRAM on exit."""
from pathlib import Path
import json
import os
import sys

assets=Path(__file__).resolve().parents[1]/'角色库'/'本地对话'
sys.path.insert(0,str(assets))
sys.path.insert(0,str(assets.parent/'TripoSR'/'cuda'))
os.environ['CUDA_CACHE_PATH']=str(assets.parent/'TripoSR'/'CUDAcache')
os.environ['TOKENIZERS_PARALLELISM']='false'
from tokenizers import Tokenizer
from safetensors import safe_open
import torch
import torch.nn.functional as F

def text(s):
    return str(s).replace('<|','').replace('|>','')[:320]

@torch.inference_mode()
def reply(req,device):
    config=json.loads((assets/'config.json').read_text('utf-8'))
    dtype=torch.bfloat16 if device=='cuda' else torch.float32
    tok=Tokenizer.from_file(str(assets/'tokenizer.json'))
    with safe_open(assets/'Qwen.safetensors',framework='pt',device='cpu') as model:
        weights={k:model.get_tensor(k).to(device=device,dtype=dtype) for k in model.keys()}
    system='你叫'+text(req['role'])+'，是一位'+text(req['style'])+'的桌面伙伴。直接回答用户的问题。用简短自然的中文和用户聊天，不超过两句话。你无法操作电脑。'
    def message(role,value):
        return '<|im_start|>'+role+'\n'+text(value)+'<|im_end|>\n'
    prompt=message('system',system)
    if req.get('memory'):
        prompt+=message('user','请记住我的个人信息：'+text(req['memory']))
        prompt+=message('assistant','记住啦。我是'+text(req['role'])+'，很高兴陪着你。')
    for user,answer in req.get('history',[])[-3:]:
        prompt+=message('user',user)+message('assistant',answer)
    prompt+=message('user',req['input'])+'<|im_start|>assistant\n'
    ids=tok.encode(prompt).ids
    heads=config['num_attention_heads']
    kv=config['num_key_value_heads']
    width=config['hidden_size']//heads
    layers=config['num_hidden_layers']
    cache=[None]*layers
    angles=config['rope_theta']**(-torch.arange(0,width,2,device=device).float()/width)
    embedding=weights['model.embed_tokens.weight']
    def rms(x,key):
        return F.rms_norm(x,(x.size(-1),),weights[key],config['rms_norm_eps'])
    result=[]
    past=0
    for step in range(86):
        pos=torch.arange(past,past+len(ids),device=device).float()
        phase=torch.outer(pos,angles).repeat(1,2).to(dtype)
        cos,sin=phase.cos(),phase.sin()
        def rotate(x):
            a,b=x.chunk(2,dim=-1)
            return x*cos+torch.cat((-b,a),dim=-1)*sin
        x=embedding[torch.tensor(ids,device=device)]
        for i in range(layers):
            root=f'model.layers.{i}.'
            def linear(x,name):
                return F.linear(x,weights[root+name+'.weight'],weights.get(root+name+'.bias'))
            n=rms(x,root+'input_layernorm.weight')
            def project(name):
                return linear(n,'self_attn.'+name+'_proj').view(len(ids),-1,width).transpose(0,1)
            q,k,v=rotate(project('q')),rotate(project('k')),project('v')
            if past:
                k,v=[torch.cat([old,new],dim=1) for old,new in zip(cache[i],(k,v))]
            cache[i]=(k,v)
            a=F.scaled_dot_product_attention(q,k.repeat_interleave(heads//kv,0),v.repeat_interleave(heads//kv,0),is_causal=not past)
            x=x+linear(a.transpose(0,1).reshape(len(ids),-1),'self_attn.o_proj')
            n=rms(x,root+'post_attention_layernorm.weight')
            x=x+linear(F.silu(linear(n,'mlp.gate_proj'))*linear(n,'mlp.up_proj'),'mlp.down_proj')
        logits=F.linear(rms(x[-1],'model.norm.weight'),embedding).float()
        if result:
            indices=torch.tensor(result,device=device)
            scores=logits[indices]
            logits[indices]=torch.where(scores>0,scores/1.11,scores*1.11)
        token=int(logits.argmax())
        if token>=151643: break
        result.append(token)
        past+=len(ids)
        ids=[token]
        if len(result)>43 and tok.decode(result).endswith(('。','！','？')): break
    return tok.decode(result).strip().rstrip('�')

if __name__=='__main__':
    torch.set_num_threads(6)
    req=json.loads(sys.stdin.buffer.read().decode('utf-8-sig'))
    use_gpu=torch.cuda.is_available() and torch.cuda.mem_get_info()[0]>2050*1024**2
    try:
        result=reply(req,'cuda' if use_gpu else 'cpu')
    except torch.cuda.OutOfMemoryError:
        result=None
    if result is None:
        torch.cuda.empty_cache()
        result=reply(req,'cpu')
    print(result)
