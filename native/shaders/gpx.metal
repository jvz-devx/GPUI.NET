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

static float4 quad_background(GQuad q, float2 p) {
    if (q.bg.kind == 0u) return premul(q.bg.c0);
    // CSS-like linear gradient: angle 0 = bottom→top, 90 = left→right.
    float a = q.bg.angle * (M_PI_F / 180.0);
    float2 dir = float2(sin(a), -cos(a));
    float2 size = float2(q.bounds.w, q.bounds.h);
    float span = abs(size.x * dir.x) + abs(size.y * dir.y);
    float2 center = float2(q.bounds.x, q.bounds.y) + size * 0.5;
    float t = dot(p - center, dir) / max(span, 1e-4) + 0.5;
    float range = max(q.bg.stop1 - q.bg.stop0, 1e-5);
    t = saturate((t - q.bg.stop0) / range);
    return mix(premul(q.bg.c0), premul(q.bg.c1), t);
}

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

fragment float4 shadow_fragment(VOut in [[stage_in]], const device GShadow* shadows [[buffer(0)]]) {
    GShadow s = shadows[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, s.mask)) discard_fragment();
    float2 origin = float2(s.bounds.x, s.bounds.y), size = float2(s.bounds.w, s.bounds.h);
    float alpha;
    float sigma = s.blur * 0.5;
    if (sigma < 0.05) {
        alpha = saturate(0.5 - rounded_rect_distance(p, origin, size, s.radii));
    } else {
        float2 half_size = size * 0.5;
        float2 rel = p - (origin + half_size);
        float radius = rel.x < 0.0 ? (rel.y < 0.0 ? s.radii.tl : s.radii.bl) : (rel.y < 0.0 ? s.radii.tr : s.radii.br);
        radius = min(radius, min(half_size.x, half_size.y));
        // Integrate only over rows that belong to the shape and lie within 3 sigma.
        float lo = max(rel.y - 3.0 * sigma, -half_size.y), hi = min(rel.y + 3.0 * sigma, half_size.y);
        float step = max(hi - lo, 0.0) / 6.0;
        alpha = 0.0;
        for (int i = 0; i < 6; i++) {
            float y = lo + step * (float(i) + 0.5);
            alpha += shadow_row(rel.x, y, sigma, radius, half_size) * gaussian(rel.y - y, sigma) * step;
        }
        alpha = saturate(alpha);
    }
    return premul(s.color) * alpha;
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

fragment float4 surface_fragment(VOut in [[stage_in]], const device GSurface* s [[buffer(0)]], texture2d<float> tex [[texture(0)]]) {
    constexpr sampler lin(coord::normalized, address::clamp_to_edge, filter::linear);
    GSurface q = s[in.inst];
    float2 p = in.position.xy;
    if (outside_mask(p, q.mask)) discard_fragment();
    float d = rounded_rect_distance(p, float2(q.bounds.x, q.bounds.y), float2(q.bounds.w, q.bounds.h), q.radii);
    float cover = saturate(0.5 - d) * q.opacity;
    if (cover <= 0.0) discard_fragment();
    float4 c = tex.sample(lin, in.uv);          // straight alpha
    float a = c.a * cover;
    return float4(c.rgb * a, a);
}
