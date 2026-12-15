"""One shared Hunyuan3D-2mv latent for a calibrated turnaround."""
import hashlib
from pathlib import Path
import sys
from HunyuanInference import LIBRARY  # sets up local CUDA and offline model paths

MODEL=LIBRARY/'Hunyuan3D-2mv'/'hunyuan3d-dit-v2-mv'


def infer(folder):
    import numpy as np
    import torch
    from PIL import Image
    from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline
    if not torch.cuda.is_available():
        raise RuntimeError('多视角重建需要可用的 CUDA 显卡。')
    config=MODEL/'config.yaml'
    weights=MODEL/'model.fp16.safetensors'
    if hashlib.sha256(config.read_bytes()).hexdigest()!='315fd5bf601d1d103130b9fda202f1bd28eda495e68ed1621bc823d5519c5e5b':
        raise ValueError('混元多视角配置不匹配。')
    with weights.open('rb') as stream:
        if hashlib.file_digest(stream,'sha256').hexdigest()!='d36f5881bcdc56726b73e517cd444c13c60732431622da7268145355c8d38e9c':
            raise ValueError('混元多视角权重校验失败。')
    torch.set_num_threads(6)
    views={key:Image.open(folder/(key+'.png')).convert('RGBA')
           for key in ('front','left','back','right') if (folder/(key+'.png')).exists()}
    if 'front' not in views or 'left' not in views or 'back' not in views:
        raise ValueError('需要正面、侧面和背面。')
    print('Joint views:',list(views),torch.cuda.get_device_name(),flush=True)
    pipe=Hunyuan3DDiTFlowMatchingPipeline.from_single_file(
        str(weights),str(config),use_safetensors=True,device='cpu')
    pipe.device=torch.device('cuda')
    for module in (pipe.conditioner,pipe.model,pipe.vae):
        module.eval()
    # Keep just one stage resident. The desktop shares the 8 GiB device.
    pipe.conditioner.cuda()
    def denoise(module,args):
        hook.remove()
        pipe.conditioner.cpu()
        torch.cuda.empty_cache()
        module.cuda()
    hook=pipe.model.register_forward_pre_hook(denoise)
    latent=pipe(image=views,num_inference_steps=30,guidance_scale=5.,
                generator=torch.Generator(device='cuda').manual_seed(42),
                output_type='latent',enable_pbar=False)
    pipe.model.cpu()
    torch.cuda.empty_cache()
    print('Decoding',tuple(latent.shape),flush=True)
    pipe.vae.cuda()
    with torch.inference_mode():
        features=pipe.vae(latent/pipe.vae.scale_factor)
        mesh=pipe.vae.latents2mesh(features,bounds=1.01,octree_resolution=384,
              mc_level=0.,num_chunks=8192,enable_pbar=False)[0]
    if mesh is None or not np.isfinite(mesh.mesh_v).all():
        raise ValueError('没有生成有效三维表面。')
    np.savez(folder/'shape.npz',v=mesh.mesh_v,f=mesh.mesh_f)
    print('Vertices:',len(mesh.mesh_v),'Peak CUDA MiB:',torch.cuda.max_memory_allocated()//1048576)


if __name__=='__main__':
    infer(Path(sys.argv[1]))
