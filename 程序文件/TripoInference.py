"""Local PyTorch inference for the published stabilityai/TripoSR checkpoint."""
import sys
from pathlib import Path

import numpy as np
from PIL import Image
GPU_RUNTIME = Path(__file__).resolve().parent.parent / '角色库' / 'TripoSR' / 'cuda'
if GPU_RUNTIME.is_dir():
    sys.path.insert(0,str(GPU_RUNTIME))
import torch
import torch.nn.functional as F

ROOT = Path(__file__).resolve().parent.parent / '角色库' / 'TripoSR'


@torch.inference_mode()
def infer(source, target, cpu=False):
    torch.set_num_threads(min(torch.get_num_threads(), 8))
    w = torch.load(ROOT/'model.ckpt', weights_only=True, mmap=True, map_location='cpu')
    device = 'cuda' if not cpu and torch.cuda.is_available() else 'cpu'
    if device == 'cuda':
        w={key:value.to(device) for key,value in w.items()}
        torch.backends.cuda.matmul.allow_tf32 = True
    print("Device:",torch.cuda.get_device_name(0) if device=='cuda' else 'CPU',flush=True)
    def linear(x, layer):
        return F.linear(x, w[layer+'.weight'], w.get(layer+'.bias'))

    def norm(x, layer, eps=1e-5):
        return F.layer_norm(x, (x.size(-1),), w[layer+'.weight'], w[layer+'.bias'], eps)

    def attention(q, k, v):
        def split(t):
            return t.reshape(1, t.shape[1], -1, 64).transpose(1,2)
        a = F.scaled_dot_product_attention(split(q),split(k),split(v))
        return a.transpose(1,2).reshape_as(q)

    # Image encoder (ViT-B/16), interpolate the learned 14 x 14 patch positions.
    im = np.asarray(Image.open(source).convert('RGB').resize((512,512)), dtype=np.float32)/255
    x = (torch.from_numpy(im)-torch.tensor([.485,.456,.406])) / torch.tensor([.229,.224,.225])
    p = 'image_tokenizer.model.'
    emb = p+'embeddings.'
    proj = emb+'patch_embeddings.projection.'
    x = F.conv2d(x.to(device).permute(2,0,1)[None], w[proj+'weight'], w[proj+'bias'], stride=16)
    pos = w[emb+'position_embeddings']
    grid = pos[:,1:].transpose(1,2).reshape(1,768,14,14)
    grid = F.interpolate(grid, scale_factor=32.1/14, mode='bicubic', align_corners=False)
    x = torch.cat([w[emb+'cls_token']+pos[:,:1],(x+grid).flatten(2).transpose(1,2)],1)
    for i in range(12):
        pre = p+f'encoder.layer.{i}.'
        a = norm(x,pre+'layernorm_before',1e-12)
        x = x + linear(attention(*(linear(a,pre+'attention.attention.'+j) for j in ('query','key','value'))),
                       pre+'attention.output.dense')
        a = norm(x,pre+'layernorm_after',1e-12)
        x = x + linear(F.gelu(linear(a,pre+'intermediate.dense')),pre+'output.dense')
    image = norm(x,p+'layernorm',1e-12)
    base = w['tokenizer.embeddings'].permute(1,0,2,3).reshape(1,1024,-1)
    x = F.group_norm(base,32,w['backbone.norm.weight'],w['backbone.norm.bias'],1e-6)
    x = linear(x.transpose(1,2),'backbone.proj_in')
    for i in range(16):
        prefix = f'backbone.transformer_blocks.{i}.'
        for j in (1,2):
            a = norm(x,prefix+'norm'+str(j))
            context = image if j==2 else a
            layer = prefix+f'attn{j}.'
            out = attention(linear(a,layer+'to_q'),linear(context,layer+'to_k'),linear(context,layer+'to_v'))
            x = x + linear(out,layer+'to_out.0')
        hidden, gate = linear(norm(x,prefix+'norm3'),prefix+'ff.net.0.proj').chunk(2,-1)
        x = x + linear(hidden*F.gelu(gate),prefix+'ff.net.2')
    planes = (base+linear(x,'backbone.proj_out').transpose(1,2)).reshape(1024,3,32,32).transpose(0,1)
    planes = F.conv_transpose2d(planes,w['post_processor.upsample.weight'],w['post_processor.upsample.bias'],stride=2)
    # Evaluate the scene in slabs to cap working memory on CPUs.
    n = 152
    axis = torch.linspace(-1,1,n,device=device)
    voxels = np.empty((n,n,n,4),np.float32)
    for start in range(0,n,3):
        x,y,z = torch.meshgrid(axis[start:start+3],axis,axis,indexing='ij')
        uv = torch.stack([torch.stack([a,b],-1) for a,b in [(x,y),(x,z),(y,z)]]).reshape(3,1,-1,2)
        features = F.grid_sample(planes,uv,align_corners=False).reshape(120,-1).T
        for j in range(0,18,2):
            features = F.silu(linear(features,f'decoder.layers.{j}'))
        out = linear(features,'decoder.layers.18')
        out[:,1:] = torch.sigmoid(out[:,1:])
        voxels[start:start+3] = out.view(-1,n,n,4).cpu().numpy()
    if not np.isfinite(voxels).all():
        raise ValueError("Invalid density field")
    if device=='cuda':
        print("Peak CUDA MiB:",torch.cuda.max_memory_allocated()//1048576,flush=True)
    np.save(target,voxels)


if __name__ == '__main__':
    try:
        infer(sys.argv[1],sys.argv[2])
    except torch.cuda.OutOfMemoryError:
        pass
    else:
        sys.exit(0)
    torch.cuda.empty_cache()
    infer(sys.argv[1],sys.argv[2],cpu=True)
