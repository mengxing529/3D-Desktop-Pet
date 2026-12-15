"""Local shape inference in the desktop pet's isolated CUDA interpreter."""
import hashlib
import os
import sys
from pathlib import Path

LIBRARY = Path(__file__).resolve().parents[1] / '角色库'
ROOT = LIBRARY / 'Hunyuan3D-2mini'
MODEL = ROOT / 'hunyuan3d-dit-v2-mini'
sys.path[:0] = [str(ROOT/'runtime'), str(LIBRARY/'TripoSR'/'cuda')]
os.environ.update(HF_HUB_OFFLINE='1', HF_HOME=str(ROOT), HF_HUB_DISABLE_TELEMETRY='1',
                  CUDA_CACHE_PATH=str(LIBRARY/'TripoSR'/'CUDAcache'))


def reconstruct(images):
    import numpy as np
    import torch
    from PIL import Image
    if not torch.cuda.is_available():
        raise RuntimeError('没有可用 CUDA 设备')
    from hy3dgen.shapegen import Hunyuan3DDiTFlowMatchingPipeline
    torch.set_num_threads(6)
    config=MODEL/'config.yaml'
    # The library imports the classes named by this configuration.
    if hashlib.sha256(config.read_bytes()).hexdigest()!='cabcba7f6115752c8fe5b370e12bf714936f70377a8a80f151872f76c2d64609':
        raise ValueError('混元模型配置不匹配')
    pipe=Hunyuan3DDiTFlowMatchingPipeline.from_single_file(
        str(MODEL/'model.fp16.safetensors'),str(config),use_safetensors=True,device='cpu')
    # Run one stage at a time. The desktop and renderer share an 8 GB card.
    pipe.device=torch.device('cuda')
    for module in (pipe.conditioner,pipe.model,pipe.vae):
        module.eval()
    for source in images:
        image=Image.open(source).convert('RGBA')
        pipe.conditioner.to('cuda')
        pipe.model.to('cuda')
        latent=pipe(image=image,num_inference_steps=32,guidance_scale=5,
                    generator=torch.Generator(device='cuda').manual_seed(42),
                    output_type='latent',enable_pbar=False)
        pipe.conditioner.cpu()
        pipe.model.cpu()
        torch.cuda.empty_cache()
        pipe.vae.to('cuda')
        with torch.inference_mode():
            mesh=pipe.vae.latents2mesh(pipe.vae(latent/pipe.vae.scale_factor),
                bounds=1.01,octree_resolution=192,mc_level=0.,num_chunks=10000,enable_pbar=False)[0]
        pipe.vae.cpu()
        torch.cuda.empty_cache()
        if mesh is None or not np.isfinite(mesh.mesh_v).all() or len(mesh.mesh_v)<500:
            raise ValueError('混元未生成有效表面')
        np.savez(Path(source).with_suffix('.npz'),vertices=mesh.mesh_v,faces=mesh.mesh_f)
        print('Surface:',len(mesh.mesh_v),flush=True)
    print('Peak CUDA MiB:',torch.cuda.max_memory_allocated()//1048576,flush=True)


if __name__=='__main__':
    reconstruct(sys.argv[1:])
