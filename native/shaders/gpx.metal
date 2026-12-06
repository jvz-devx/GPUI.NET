// Gpx Metal shaders (agent A). Original implementation; behavior modeled on the primitive set of
// gpui/src/scene.rs (quads, shadows, underlines, monochrome/polychrome sprites) — no upstream shader code is used.
// All positions are device pixels with a top-left origin. Colors arrive straight-alpha and are premultiplied here;
// the pipelines blend with (ONE, ONE_MINUS_SRC_ALPHA).
#include <metal_stdlib>
using namespace metal;

// Mirrors of the C# Gpx.* structs (only 4-byte scalars → identical packing on both sides).
struct GBounds { float x, y, w, h; };
struct GColor { float r, g, b, a; };
struct GCorners { float tl, tr, br, bl; };
struct GEdges { float top, right, bottom, left; };
struct GBackground { uint kind; float angle; GColor c0; float stop0; GColor c1; float stop1; };
struct GQuad { uint order; uint border_style; GBounds bounds; GBounds mask; GBackground bg; GColor border_color; GCorners radii; GEdges border; };
struct GShadow { uint order; float blur; GBounds bounds; GCorners radii; GBounds mask; GColor color; };
struct GUnderline { uint order; uint wavy; GBounds bounds; GBounds mask; GColor color; float thickness; float pad; };
struct GTile { uint tex_index; uint tex_kind; uint tile_id; int padding; int x, y, w, h; };
struct GMono { uint order; uint pad; GBounds bounds; GBounds mask; GColor color; GTile tile; };
struct GPoly { uint order; uint grayscale; float opacity; float pad; GBounds bounds; GBounds mask; GCorners radii; GTile tile; };

struct Uniforms { float2 viewport; float2 atlas_size; };

struct VOut {
    float4 position [[position]];
    float2 uv;
    uint inst [[flat]];
};

static float2 corner_of(uint vid) { return float2(float(vid & 1u), float((vid >> 1) & 1u)); }

static float4 ndc(float2 p, float2 viewport) {
    return float4(p.x / viewport.x * 2.0 - 1.0, 1.0 - p.y / viewport.y * 2.0, 0.0, 1.0);
}

static float4 premul(GColor c) { return float4(c.r * c.a, c.g * c.a, c.b * c.a, c.a); }

static bool outside_mask(float2 p, GBounds m) {
    return p.x < m.x || p.y < m.y || p.x >= m.x + m.w || p.y >= m.y + m.h;
}

// Signed distance from p to a rounded rectangle (negative inside).
static float rounded_rect_distance(float2 p, float2 origin, float2 size, GCorners r) {
    float2 half_size = size * 0.5;
    float2 rel = p - (origin + half_size);
    float radius = rel.x < 0.0 ? (rel.y < 0.0 ? r.tl : r.bl) : (rel.y < 0.0 ? r.tr : r.br);
    radius = min(radius, min(half_size.x, half_size.y));
    float2 q = abs(rel) - half_size + radius;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

// ------------------------------------------------------------------------------------------------ quads
vertex VOut quad_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                        const device GQuad* quads [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GQuad q = quads[iid];
    float2 p = float2(q.bounds.x, q.bounds.y) + corner_of(vid) * float2(q.bounds.w, q.bounds.h);
    VOut o; o.position = ndc(p, u.viewport); o.uv = float2(0); o.inst = iid; return o;
}

// Oklab (Björn Ottosson's published sRGB-linear <-> Oklab matrices), used by BackgroundKind.LinearGradientOklab.
static float3 srgb_to_linear(float3 c) { return select(pow((c + 0.055) / 1.055, 2.4), c / 12.92, c <= 0.04045); }
static float3 linear_to_srgb(float3 c) { return select(1.055 * pow(c, 1.0 / 2.4) - 0.055, c * 12.92, c <= 0.0031308); }
static float3 to_oklab(float3 srgb) {
    float3 c = srgb_to_linear(saturate(srgb));
    float3 lms = float3(0.4122214708 * c.r + 0.5363325363 * c.g + 0.0514459929 * c.b,
                        0.2119034982 * c.r + 0.6806995451 * c.g + 0.1073969566 * c.b,
                        0.0883024619 * c.r + 0.2817188376 * c.g + 0.6299787005 * c.b);
    lms = pow(max(lms, 0.0), 1.0 / 3.0);
    return float3(0.2104542553 * lms.x + 0.7936177850 * lms.y - 0.0040720468 * lms.z,
                  1.9779984951 * lms.x - 2.4285922050 * lms.y + 0.4505937099 * lms.z,
                  0.0259040371 * lms.x + 0.7827717662 * lms.y - 0.8086757660 * lms.z);
}
static float3 from_oklab(float3 lab) {
    float3 lms = float3(lab.x + 0.3963377774 * lab.y + 0.2158037573 * lab.z,
                        lab.x - 0.1055613458 * lab.y - 0.0638541728 * lab.z,
                        lab.x - 0.0894841775 * lab.y - 1.2914855480 * lab.z);
    lms = lms * lms * lms;
    float3 c = float3(4.0767416621 * lms.x - 3.3077115913 * lms.y + 0.2309699292 * lms.z,
                      -1.2684380046 * lms.x + 2.6097574011 * lms.y - 0.3413193965 * lms.z,
                      -0.0041960863 * lms.x - 0.7034186147 * lms.y + 1.7076147010 * lms.z);
    return linear_to_srgb(saturate(c));
}

// Background kinds: 0 solid, 1 linear gradient (sRGB), 2 slash pattern (stop0 stripe width, stop1 gap, along x; stripes of constant
// x + y), 3 checkerboard (stop0 cell, odd cells painted), 4 linear gradient interpolated in Oklab. Pattern origin = bounds top-left.
static float4 background_at(GBackground bg, GBounds bounds, float2 p) {
    if (bg.kind == 0u) return premul(bg.c0);
    float2 rel = p - float2(bounds.x, bounds.y);
    if (bg.kind == 2u) {
        float sum = bg.stop0 + bg.stop1;
        if (sum <= 0.0) return float4(0);
        float period = sum * M_SQRT1_2_F, half_w = period * (bg.stop0 / sum) * 0.5;
        float u = (rel.x + rel.y) * M_SQRT1_2_F;
        float m = u - period * floor(u / period);
        float d = min(m, period - m);                     // distance to the stripe centre line (px)
        return premul(bg.c0) * saturate(half_w + 0.5 - d);
    }
    if (bg.kind == 3u) {
        if (bg.stop0 <= 0.0) return float4(0);
        float2 cell = floor(rel / bg.stop0);
        return (int(cell.x + cell.y) & 1) != 0 ? premul(bg.c0) : float4(0);
    }
    // CSS-like linear gradient: angle 0 = bottom→top, 90 = left→right.
    float a = bg.angle * (M_PI_F / 180.0);
    float2 dir = float2(sin(a), -cos(a));
    float2 size = float2(bounds.w, bounds.h);
    float span = abs(size.x * dir.x) + abs(size.y * dir.y);
    float2 center = float2(bounds.x, bounds.y) + size * 0.5;
    float t = dot(p - center, dir) / max(span, 1e-4) + 0.5;
    float range = max(bg.stop1 - bg.stop0, 1e-5);
    t = saturate((t - bg.stop0) / range);
    if (bg.kind == 4u) {
        float3 lab = mix(to_oklab(float3(bg.c0.r, bg.c0.g, bg.c0.b)), to_oklab(float3(bg.c1.r, bg.c1.g, bg.c1.b)), t);
        float a = mix(bg.c0.a, bg.c1.a, t);
        return float4(from_oklab(lab) * a, a);
    }
    return mix(premul(bg.c0), premul(bg.c1), t);
}

static float4 quad_background(GQuad q, float2 p) { return background_at(q.bg, q.bounds, p); }

fragment float4 quad_fragment(VOut in [[stage_in]], const device GQuad* quads [[buffer(0)]]) {
    GQuad q = quads[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, q.mask)) discard_fragment();
    float2 origin = float2(q.bounds.x, q.bounds.y), size = float2(q.bounds.w, q.bounds.h);
    float outer_d = rounded_rect_distance(p, origin, size, q.radii);
    float outer = saturate(0.5 - outer_d);
    if (outer <= 0.0) discard_fragment();
    float4 bg = quad_background(q, p);
    bool has_border = q.border.top > 0.0 || q.border.right > 0.0 || q.border.bottom > 0.0 || q.border.left > 0.0;
    if (!has_border) return bg * outer;

    float2 inner_origin = origin + float2(q.border.left, q.border.top);
    float2 inner_size = size - float2(q.border.left + q.border.right, q.border.top + q.border.bottom);
    float inner = 0.0;
    if (inner_size.x > 0.0 && inner_size.y > 0.0) {
        GCorners ir;
        ir.tl = max(0.0, q.radii.tl - max(q.border.left, q.border.top));
        ir.tr = max(0.0, q.radii.tr - max(q.border.right, q.border.top));
        ir.br = max(0.0, q.radii.br - max(q.border.right, q.border.bottom));
        ir.bl = max(0.0, q.radii.bl - max(q.border.left, q.border.bottom));
        inner = saturate(0.5 - rounded_rect_distance(p, inner_origin, inner_size, ir));
    }
    float4 border = premul(q.border_color);
    if (q.border_style == 1u && inner < 1.0) {
        // Dashed: pick the nearest edge, dash length = 2x that edge's width, equal gaps.
        float dl = p.x - origin.x, dr = origin.x + size.x - p.x, dt = p.y - origin.y, db = origin.y + size.y - p.y;
        float m = min(min(dl, dr), min(dt, db));
        float w; float along;
        if (m == dt) { w = q.border.top; along = p.x - origin.x; }
        else if (m == db) { w = q.border.bottom; along = p.x - origin.x; }
        else if (m == dl) { w = q.border.left; along = p.y - origin.y; }
        else { w = q.border.right; along = p.y - origin.y; }
        float dash = max(2.0 * w, 1.0);
        if (fmod(along, 2.0 * dash) >= dash) border = float4(0);
    }
    // Background extends under the border (CSS background-clip: border-box); the border is composited over it.
    float4 ring = border + bg * (1.0 - border.a);
    return mix(ring, bg, inner) * outer;
}

// ------------------------------------------------------------------------------------------------ shadows
// Gaussian-blurred rounded rectangle: exact erf integral along x, numeric integration along y.
static float2 erf_approx(float2 x) {
    float2 s = sign(x), a = abs(x);
    float2 t = 1.0 + (0.278393 + (0.230389 + 0.078108 * (a * a)) * a) * a;
    t *= t;
    return s - s / (t * t);
}
static float gaussian(float x, float sigma) {
    return exp(-(x * x) / (2.0 * sigma * sigma)) / (sqrt(2.0 * M_PI_F) * sigma);
}
static float shadow_row(float x, float y, float sigma, float radius, float2 half_size) {
    float d = min(half_size.y - radius - abs(y), 0.0);
    float extent = half_size.x - radius + sqrt(max(0.0, radius * radius - d * d));
    float2 v = 0.5 + 0.5 * erf_approx((x + float2(-extent, extent)) * (sqrt(0.5) / sigma));
    return v.y - v.x;
}

vertex VOut shadow_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                          const device GShadow* shadows [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GShadow s = shadows[iid];
    float margin = 3.0 * max(s.blur * 0.5, 0.0) + 1.0;
    float2 origin = float2(s.bounds.x, s.bounds.y) - margin;
    float2 size = float2(s.bounds.w, s.bounds.h) + 2.0 * margin;
    float2 p = origin + corner_of(vid) * size;
    VOut o; o.position = ndc(p, u.viewport); o.uv = float2(0); o.inst = iid; return o;
}

// Coverage of a rounded rect blurred with a Gaussian of the given sigma (hard, antialiased edge when sigma is ~0).
static float blurred_rrect(float2 p, float2 origin, float2 size, GCorners radii, float sigma) {
    if (sigma < 0.05) return saturate(0.5 - rounded_rect_distance(p, origin, size, radii));
    float2 half_size = size * 0.5;
    float2 rel = p - (origin + half_size);
    float radius = rel.x < 0.0 ? (rel.y < 0.0 ? radii.tl : radii.bl) : (rel.y < 0.0 ? radii.tr : radii.br);
    radius = min(radius, min(half_size.x, half_size.y));
    // Integrate only over rows that belong to the shape and lie within 3 sigma.
    float lo = max(rel.y - 3.0 * sigma, -half_size.y), hi = min(rel.y + 3.0 * sigma, half_size.y);
    float step = max(hi - lo, 0.0) / 6.0;
    float alpha = 0.0;
    for (int i = 0; i < 6; i++) {
        float y = lo + step * (float(i) + 0.5);
        alpha += shadow_row(rel.x, y, sigma, radius, half_size) * gaussian(rel.y - y, sigma) * step;
    }
    return saturate(alpha);
}

fragment float4 shadow_fragment(VOut in [[stage_in]], const device GShadow* shadows [[buffer(0)]]) {
    GShadow s = shadows[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, s.mask)) discard_fragment();
    float alpha = blurred_rrect(p, float2(s.bounds.x, s.bounds.y), float2(s.bounds.w, s.bounds.h), s.radii, s.blur * 0.5);
    return premul(s.color) * alpha;
}

// ------------------------------------------------------------------------------------------------ inset shadows (style #7)
// Painted inside the element's rounded rect, everywhere except a (blurred) hole: alpha = color.a × coverage(element) ×
// (1 − blurred coverage(hole)). Same blur falloff as drop shadows. CSS box-shadow inset behaviour, upstream paint_inset_shadows.
struct GInsetShadow { uint order; float blur; GBounds bounds; GCorners radii; GBounds mask; GColor color; GBounds hole; GCorners hole_radii; };

vertex VOut inset_shadow_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                                const device GInsetShadow* s [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GInsetShadow sh = s[iid];
    float2 p = float2(sh.bounds.x, sh.bounds.y) + corner_of(vid) * float2(sh.bounds.w, sh.bounds.h);
    VOut o; o.position = ndc(p, u.viewport); o.uv = float2(0); o.inst = iid; return o;
}

fragment float4 inset_shadow_fragment(VOut in [[stage_in]], const device GInsetShadow* s [[buffer(0)]]) {
    GInsetShadow sh = s[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, sh.mask)) discard_fragment();
    float element = saturate(0.5 - rounded_rect_distance(p, float2(sh.bounds.x, sh.bounds.y), float2(sh.bounds.w, sh.bounds.h), sh.radii));
    float hole = (sh.hole.w > 0.0 && sh.hole.h > 0.0)
        ? blurred_rrect(p, float2(sh.hole.x, sh.hole.y), float2(sh.hole.w, sh.hole.h), sh.hole_radii, sh.blur * 0.5) : 0.0;
    float alpha = element * (1.0 - hole);
    if (alpha <= 0.0) discard_fragment();
    return premul(sh.color) * alpha;
}

// ------------------------------------------------------------------------------------------------ underlines
vertex VOut underline_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                             const device GUnderline* lines [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GUnderline l = lines[iid];
    float2 p = float2(l.bounds.x, l.bounds.y) + corner_of(vid) * float2(l.bounds.w, l.bounds.h);
    VOut o; o.position = ndc(p, u.viewport); o.uv = float2(0); o.inst = iid; return o;
}

fragment float4 underline_fragment(VOut in [[stage_in]], const device GUnderline* lines [[buffer(0)]]) {
    GUnderline l = lines[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, l.mask)) discard_fragment();
    if (l.wavy == 0u) return premul(l.color);
    float half_t = max(l.thickness, 1.0) * 0.5;
    float amplitude = max(l.bounds.h * 0.5 - half_t, 0.0);
    float k = M_PI_F / max(l.bounds.h, 2.0);           // wavelength = 2 * bounds height
    float x = p.x - l.bounds.x;
    float cy = l.bounds.y + l.bounds.h * 0.5;
    float wave = cy + amplitude * sin(x * k);
    float slope = amplitude * k * cos(x * k);
    float dist = abs(p.y - wave) / sqrt(1.0 + slope * slope);
    float alpha = saturate(half_t + 0.5 - dist);
    if (alpha <= 0.0) discard_fragment();
    return premul(l.color) * alpha;
}

// ------------------------------------------------------------------------------------------------ sprites
constexpr sampler atlas_sampler(coord::pixel, filter::linear, address::clamp_to_edge);

vertex VOut mono_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                        const device GMono* sprites [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GMono s = sprites[iid];
    float2 c = corner_of(vid);
    float2 p = float2(s.bounds.x, s.bounds.y) + c * float2(s.bounds.w, s.bounds.h);
    VOut o; o.position = ndc(p, u.viewport);
    o.uv = float2(float(s.tile.x), float(s.tile.y)) + c * float2(float(s.tile.w), float(s.tile.h));
    o.inst = iid; return o;
}

fragment float4 mono_fragment(VOut in [[stage_in]], const device GMono* sprites [[buffer(0)]],
                              texture2d<float> atlas [[texture(0)]]) {
    GMono s = sprites[in.inst];
    if (outside_mask(in.position.xy, s.mask)) discard_fragment();
    float coverage = atlas.sample(atlas_sampler, in.uv).r;
    return premul(s.color) * coverage;
}

vertex VOut poly_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                        const device GPoly* sprites [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GPoly s = sprites[iid];
    float2 c = corner_of(vid);
    float2 p = float2(s.bounds.x, s.bounds.y) + c * float2(s.bounds.w, s.bounds.h);
    VOut o; o.position = ndc(p, u.viewport);
    o.uv = float2(float(s.tile.x), float(s.tile.y)) + c * float2(float(s.tile.w), float(s.tile.h));
    o.inst = iid; return o;
}

fragment float4 poly_fragment(VOut in [[stage_in]], const device GPoly* sprites [[buffer(0)]],
                              texture2d<float> atlas [[texture(0)]]) {
    GPoly s = sprites[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, s.mask)) discard_fragment();
    float4 c = atlas.sample(atlas_sampler, in.uv);   // premultiplied
    if (s.grayscale != 0u) {
        float l = dot(c.rgb, float3(0.2126, 0.7152, 0.0722));
        c.rgb = float3(l);
    }
    float edge = saturate(0.5 - rounded_rect_distance(p, float2(s.bounds.x, s.bounds.y), float2(s.bounds.w, s.bounds.h), s.radii));
    return c * (s.opacity * edge);
}

// ------------------------------------------------------------------------------------------------ surfaces (DX13)
// App-produced images uploaded through ISurfaceHost (straight-alpha RGBA8 textures), stretched to bounds with linear filtering,
// clipped to the content mask and rounded corners, multiplied by opacity. One draw per sprite (each has its own texture).
struct GSurface { uint order; uint pad0; float opacity; float pad1; GBounds bounds; GBounds mask; GCorners radii; uint id_lo, id_hi, gen_lo, gen_hi; };

vertex VOut surface_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                           const device GSurface* s [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GSurface q = s[iid];
    float2 c = corner_of(vid);
    float2 p = float2(q.bounds.x, q.bounds.y) + c * float2(q.bounds.w, q.bounds.h);
    VOut o; o.position = ndc(p, u.viewport); o.uv = c; o.inst = iid; return o;
}

// premultiplied = 1 for GPU producer targets (DX13 phase 2): the texture already holds premultiplied colour.
fragment float4 surface_fragment(VOut in [[stage_in]], const device GSurface* s [[buffer(0)]], constant uint& premultiplied [[buffer(1)]],
                                 texture2d<float> tex [[texture(0)]]) {
    constexpr sampler lin(coord::normalized, address::clamp_to_edge, filter::linear);
    GSurface q = s[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, q.mask)) discard_fragment();
    float d = rounded_rect_distance(p, float2(q.bounds.x, q.bounds.y), float2(q.bounds.w, q.bounds.h), q.radii);
    float cover = saturate(0.5 - d) * q.opacity;
    if (cover <= 0.0) discard_fragment();
    float4 c = tex.sample(lin, in.uv);
    if (premultiplied != 0u) return c * cover;
    float a = c.a * cover;                      // straight alpha (CPU uploads)
    return float4(c.rgb * a, a);
}


// ------------------------------------------------------------------------------------------------ paths (PARITY 2.13)
// Pass 1 (path_raster_*): each path's triangles go into its own region of a 4x MSAA R16Float texture. A triangle adds its
// orientation sign (+1 when (b−a)×(c−a) > 0 in y-down device space, −1 when < 0) to every sample it covers, except where the
// per-sample interpolated Loop-Blinn coordinates give s² − t > 0 (outside a curve). Pass 2 (path_*): one quad per path at its
// paint order; coverage = fraction of samples whose winding is non-zero, times the Background sampled over the path bounds.
struct GPathVertex { float2 xy; float2 st; };
struct GPathRasterUniforms { float2 off; float2 size; uint base; uint pad0, pad1, pad2; };
struct GPathInst { float4 dst; float2 atlas; float2 pad; GBounds bounds; GBounds mask; GBackground bg; };

struct PathRasterOut {
    float4 position [[position]];
    float2 st [[sample_perspective]];
    float winding [[flat]];
};

vertex PathRasterOut path_raster_vertex(uint vid [[vertex_id]], const device GPathVertex* v [[buffer(0)]],
                                        constant GPathRasterUniforms& u [[buffer(1)]]) {
    uint first = u.base + (vid - u.base) / 3u * 3u;
    float2 a = v[first].xy, b = v[first + 1u].xy, c = v[first + 2u].xy;
    float cross_z = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
    PathRasterOut o;
    o.position = ndc(v[vid].xy + u.off, u.size);
    o.st = v[vid].st;
    o.winding = cross_z > 0.0 ? 1.0 : (cross_z < 0.0 ? -1.0 : 0.0);
    return o;
}

// Reading sample_id makes this run once per sample, so st (sample_perspective) is evaluated at each MSAA sample position.
fragment float path_raster_fragment(PathRasterOut in [[stage_in]], uint sample [[sample_id]]) {
    (void)sample;
    if (in.st.x * in.st.x - in.st.y > 0.0) discard_fragment();
    return in.winding;
}

struct PathOut {
    float4 position [[position]];
    uint inst [[flat]];
};

vertex PathOut path_vertex(uint vid [[vertex_id]], uint iid [[instance_id]],
                           const device GPathInst* paths [[buffer(0)]], constant Uniforms& u [[buffer(1)]]) {
    GPathInst pi = paths[iid];
    float2 p = pi.dst.xy + corner_of(vid) * pi.dst.zw;
    PathOut o; o.position = ndc(p, u.viewport); o.inst = iid; return o;
}

fragment float4 path_fragment(PathOut in [[stage_in]], const device GPathInst* paths [[buffer(0)]],
                              texture2d_ms<float> winding [[texture(0)]]) {
    GPathInst pi = paths[in.inst];
    float2 p = in.position.xy;
    if (pi.dst.z <= 0.0 || outside_mask(p, pi.mask)) discard_fragment();
    uint2 tc = uint2(pi.atlas + floor(p - pi.dst.xy));
    float covered = 0.0;
    for (uint s = 0u; s < 4u; s++) covered += min(abs(winding.read(tc, s).r), 1.0);
    covered *= 0.25;
    if (covered <= 0.0) discard_fragment();
    return background_at(pi.bg, pi.bounds, p) * covered;
}
