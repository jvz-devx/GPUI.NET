// Prism • six-second loop for the Workbench wgpu surface.
// Keep the sample's uniform layout and vertex / fragment entry points.
struct Uniforms {
    size: vec2f, pointer: vec2f, time: f32, pad0: f32, pad1: f32, pad2: f32,
}
@group(0) @binding(0) var<uniform> u: Uniforms;

@vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
    let v = vec2f(f32((i << 1u) & 2u), f32(i & 2u));
    return vec4f(v * 2.0 - 1.0, 0.0, 1.0);
}

fn rotate(p: vec2f, angle: f32) -> vec2f {
    let c = cos(angle);
    let s = sin(angle);
    return vec2f(p.x * c - p.y * s, p.x * s + p.y * c);
}

// A rounded glass strip with three half-twists.
fn strip(p: vec3f, t: f32) -> vec3f {
    let a = atan2(p.y, p.x);
    let w = 3.0 * a + t;
    let r = 0.309 + 0.052 * cos(w) + 0.018 * sin(2.0 * a - t);
    let q = rotate(vec2f(length(p.xy) - r, p.z - 0.14 * sin(w)),
                   1.5 * a + t + 0.31 * sin(w + t));
    let d = abs(q) - vec2f(0.106, 0.026);
    let sdf = length(max(d, vec2f(0))) + min(max(d.x, d.y), 0.0) - 0.019;
    return vec3f(sdf, q);
}

fn normal(p: vec3f, t: f32) -> vec3f {
    let e = vec2f(0.00055, 0.0);
    return normalize(vec3f(
        strip(p + e.xyy, t).x - strip(p - e.xyy, t).x,
        strip(p + e.yxy, t).x - strip(p - e.yxy, t).x,
        strip(p + e.yyx, t).x - strip(p - e.yyx, t).x));
}

fn light(d: f32, width: f32) -> f32 {
    let v = d / width;
    return exp(-v * v);
}

@fragment fn fs(@builtin(position) pixel: vec4f) -> @location(0) vec4f {
    let t = fract(u.time / 6.0) * 6.2831853;
    let uv = (pixel.xy - 0.5 * u.size) / u.size.y;
    let p = 1.14 * vec2f(uv.x, -uv.y);
    let radial = length(p);
    let glow = light(radial - 0.25, 0.25) * (1.0 - smoothstep(0.44, 0.565, radial));
    let sky = vec3f(0.022, 0.032, 0.065) + vec3f(0.025, 0.047, 0.148) * glow;
    if (radial > 0.6) { return vec4f(sky, 1.0); }

    let angle = 0.54 + 0.22 * sin(t);
    let yz = rotate(vec2f(p.y, 0.55), angle);
    let ray = vec3f(0.0, rotate(vec2f(0.0, -1.0), angle));
    var hit = vec3f(p.x, yz);
    var d = 0.0;
    for (var i = 0; i < 152; i++) {
        d = strip(hit, t).x;
        if (d < 0.00023 || hit.z < -0.37) { break; }
        hit += ray * d * 0.43;
    }
    if (d > 0.00023) { return vec4f(sky, 1.0); }

    let n = normal(hit, t);
    let refl = reflect(ray, n);
    let rim = pow(1.0 - clamp(dot(-ray, n), 0.0, 1.0), 2.4);
    let lane = strip(hit, t).y;
    let hue = dot(refl, vec3f(0.43, 0.8, -0.25)) + 1.3 * hit.y - hit.x;
    let spectral = 0.5 + 0.5 * cos(vec3f(3.9, 2.6, 0.8) + hue * 2.45 + 0.6 * sin(t));
    let lines = 0.5 + 0.5 * cos(460.0 * lane);
    let shine = dot(refl, normalize(vec3f(0.35, 0.74, 0.55)));
    var c = vec3f(0.026, 0.048, 0.19) + spectral * vec3f(0.56, 0.66, 0.95)
        * (0.25 + 0.69 * light(shine - 0.15, 0.46) + 0.17 * lines);
    c += vec3f(0.5, 0.95, 1.0) * (0.58 * light(shine - 0.39, 0.08) + 0.76 * rim);
    c += vec3f(1.0, 0.62, 0.35) * light(shine + 0.52, 0.07);
    c += vec3f(1.0, 0.82, 0.96) * light(shine - 0.83, 0.14);
    c += vec3f(0.32, 0.48, 0.8) * light(abs(lane) - 0.108, 0.0025);
    c *= smoothstep(-0.4, 0.15, hit.z) * 0.68 + 0.32;
    return vec4f(c, 1.0);
}
