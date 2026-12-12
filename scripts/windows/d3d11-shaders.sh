#!/usr/bin/env bash
# Offline step 1. Naga CLI 30.0.1 and SPIRV-Cross 1.4.363.0. No runtime translator.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
src="$root/src/Gpx.Renderer.Wgpu/Shaders/gpx.wgsl"
out="${1:?pass an empty output directory}"
mkdir -p "$out"
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
# One entry point at a time: SM5 has no descriptor sets, so unused resources from other
# pipelines must not occupy the same register. b1 carries WGSL's first vertex and instance.
for kind in shadow quad underline mono poly surface path inset_shadow path_cov; do
    for stage in vs fs; do
        entry="${stage}_$kind"
        naga --keep-coordinate-space --entry-point "$entry" "$src" "$work/shader.spv"
        spirv-val "$work/shader.spv"
        spirv-cross "$work/shader.spv" --hlsl --shader-model 50 --entry "$entry" \
            --hlsl-support-nonzero-basevertex-baseinstance --hlsl-basevertex-baseinstance-binding 1 0 \
            --output "$out/$entry.hlsl"
    done
done
cp "$src" "$out/gpx.wgsl"
