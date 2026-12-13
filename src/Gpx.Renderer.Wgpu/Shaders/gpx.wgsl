// Primitive semantics match native/shaders/gpx.metal within a small pixel tolerance. Coordinates: device pixels, top-left origin.
// Colors arrive straight-alpha sRGB-encoded and are premultiplied here; blending (One, OneMinusSrcAlpha) into a non-sRGB (unorm)
// target happens on sRGB-encoded values, like the Metal lane. Instance data: one read-only storage buffer per kind holding the C#
// structs verbatim (all members are 4-byte scalars, so WGSL's struct layout equals the C# sequential layout). Draws are
// instanced triangle strips (4 vertices per primitive) using first_instance to address a batch.

struct Globals { viewport: vec2<f32>, pad: vec2<f32> }

struct GQuad {
    order: u32, border_style: u32,
    bx: f32, by: f32, bw: f32, bh: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    bg_kind: u32, bg_angle: f32,
    c0r: f32, c0g: f32, c0b: f32, c0a: f32, stop0: f32,
    c1r: f32, c1g: f32, c1b: f32, c1a: f32, stop1: f32,
    bcr: f32, bcg: f32, bcb: f32, bca: f32,
    r_tl: f32, r_tr: f32, r_br: f32, r_bl: f32,
    w_top: f32, w_right: f32, w_bottom: f32, w_left: f32,
}

struct GShadow {
    order: u32, blur: f32,
    bx: f32, by: f32, bw: f32, bh: f32,
    r_tl: f32, r_tr: f32, r_br: f32, r_bl: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    cr: f32, cg: f32, cb: f32, ca: f32,
}

struct GUnderline {
    order: u32, wavy: u32,
    bx: f32, by: f32, bw: f32, bh: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    cr: f32, cg: f32, cb: f32, ca: f32,
    thickness: f32, pad: f32,
}

struct GMono {
    order: u32, pad: u32,
    bx: f32, by: f32, bw: f32, bh: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    cr: f32, cg: f32, cb: f32, ca: f32,
    tex_index: u32, tex_kind: u32, tile_id: u32, padding: i32, tx: i32, ty: i32, tw: i32, th: i32,
}

struct GPoly {
    order: u32, grayscale: u32, opacity: f32, pad: f32,
    bx: f32, by: f32, bw: f32, bh: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    r_tl: f32, r_tr: f32, r_br: f32, r_bl: f32,
    tex_index: u32, tex_kind: u32, tile_id: u32, padding: i32, tx: i32, ty: i32, tw: i32, th: i32,
}

// SurfaceSprite. pad0 is not core data: the renderer sets it to 1 when the surface texture holds premultiplied alpha
// (GPU-rendered native targets) and 0 for straight-alpha CPU uploads.
struct GSurface {
    order: u32, premultiplied: u32, opacity: f32, pad1: f32,
    bx: f32, by: f32, bw: f32, bh: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    r_tl: f32, r_tr: f32, r_br: f32, r_bl: f32,
    id_lo: u32, id_hi: u32, gen_lo: u32, gen_hi: u32,
}

// InsetShadow (104 bytes): element rect + radii, mask, color, hole rect + radii.
struct GInsetShadow {
    order: u32, blur: f32,
    bx: f32, by: f32, bw: f32, bh: f32,
    r_tl: f32, r_tr: f32, r_br: f32, r_bl: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    cr: f32, cg: f32, cb: f32, ca: f32,
    hx: f32, hy: f32, hw: f32, hh: f32,
    h_tl: f32, h_tr: f32, h_br: f32, h_bl: f32,
}

// Path (renderer-built, 112 bytes): bounds, mask, Background, then its region in the coverage texture (tx, ty, rw, rh) and the
// device-space origin of that region (dx, dy). rw = 0: no region (empty or no space) -> nothing drawn.
struct GPath {
    bx: f32, by: f32, bw: f32, bh: f32,
    mx: f32, my: f32, mw: f32, mh: f32,
    bg_kind: u32, bg_angle: f32,
    c0r: f32, c0g: f32, c0b: f32, c0a: f32, stop0: f32,
    c1r: f32, c1g: f32, c1b: f32, c1a: f32, stop1: f32,
    tx: f32, ty: f32, rw: f32, rh: f32, dx: f32, dy: f32, pad0: f32, pad1: f32,
}
struct GPathVertex { x: f32, y: f32, s: f32, t: f32 }

@group(0) @binding(0) var<uniform> globals: Globals;
// One binding number per kind (each pipeline's group-0 layout holds the uniform + its own storage binding).
@group(0) @binding(1) var<storage, read> shadows: array<GShadow>;
@group(0) @binding(2) var<storage, read> quads: array<GQuad>;
@group(0) @binding(3) var<storage, read> underlines: array<GUnderline>;
@group(0) @binding(4) var<storage, read> monos: array<GMono>;
@group(0) @binding(5) var<storage, read> polys: array<GPoly>;
@group(0) @binding(6) var<storage, read> surfaces: array<GSurface>;
// Paths (PrimitiveKind.Path = 6): one GPath per scene path (built by the renderer, not the core struct verbatim) and the
// scene's triangle list. The coverage pre-pass binds group 0 = {coverage-size uniform, paths, path_vertices}.
@group(0) @binding(7) var<storage, read> paths: array<GPath>;
@group(0) @binding(9) var<storage, read> path_vertices: array<GPathVertex>;
@group(0) @binding(8) var<storage, read> insets: array<GInsetShadow>;
@group(1) @binding(0) var atlas_texture: texture_2d<f32>;
@group(1) @binding(1) var atlas_sampler: sampler;
@group(1) @binding(2) var path_coverage: texture_multisampled_2d<f32>;   // path composite only (4x MSAA R16Float winding sums)

struct VOut {
    @builtin(position) position: vec4<f32>,
    @location(0) uv: vec2<f32>,
    @location(1) @interpolate(flat) inst: u32,
}

fn unit_corner(vid: u32) -> vec2<f32> { return vec2<f32>(f32(vid & 1u), f32((vid >> 1u) & 1u)); }

fn to_clip(p: vec2<f32>) -> vec4<f32> {
    return vec4<f32>(p.x / globals.viewport.x * 2.0 - 1.0, 1.0 - p.y / globals.viewport.y * 2.0, 0.0, 1.0);
}

fn premultiply(c: vec4<f32>) -> vec4<f32> { return vec4<f32>(c.rgb * c.a, c.a); }

// True when p lies outside the clip rectangle (origin m.xy, size m.zw); masks are half-open like the Metal lane.
fn clipped(p: vec2<f32>, m: vec4<f32>) -> bool {
    return p.x < m.x || p.y < m.y || p.x >= m.x + m.z || p.y >= m.y + m.w;
}

// Signed distance to a rounded rectangle, negative inside. radii = (top-left, top-right, bottom-right, bottom-left).
fn rrect_sdf(p: vec2<f32>, origin: vec2<f32>, size: vec2<f32>, radii: vec4<f32>) -> f32 {
    let half_size = size * 0.5;
    let rel = p - (origin + half_size);
    var r: f32;
    if (rel.x < 0.0) { r = select(radii.w, radii.x, rel.y < 0.0); } else { r = select(radii.z, radii.y, rel.y < 0.0); }
    r = min(r, min(half_size.x, half_size.y));
    let q = abs(rel) - half_size + vec2<f32>(r);
    return length(max(q, vec2<f32>(0.0))) + min(max(q.x, q.y), 0.0) - r;
}

// A quad is drawn as up to four rectangles in one 22-vertex triangle strip (WgpuRenderer.Encode; vertices 0-3 the first
// rectangle, then 6 per further rectangle: two repeated vertices that make degenerate triangles, then its four corners). Every
// rectangle is clipped to the content mask, whose pixels fs_quad discards anyway. A filled quad uses the first rectangle only. A
// hollow quad (transparent solid fill, so only its border shows) skips its inside: a pixel farther than border width + corner
// radius + 1 from every edge has inner coverage 1 there and blends nothing. The rectangles share exact edge coordinates, so the
// rasterizer's fill rule draws each pixel once.
fn quad_piece(q: GQuad, k: u32) -> vec4<f32> {   // (x0, y0, x1, y1) of rectangle k, or an empty one
    let b0 = vec2<f32>(q.bx, q.by);
    let b1 = b0 + vec2<f32>(q.bw, q.bh);
    let r0 = max(b0, vec2<f32>(q.mx, q.my));
    let r1 = max(r0, min(b1, vec2<f32>(q.mx + q.mw, q.my + q.mh)));
    let hollow = q.bg_kind == 0u && q.c0a <= 0.0;
    if (!hollow) { return select(vec4<f32>(r0, r0), vec4<f32>(r0, r1), k == 0u); }
    let t0 = vec2<f32>(q.w_left + max(q.r_tl, q.r_bl), q.w_top + max(q.r_tl, q.r_tr)) + 1.0;
    let t1 = vec2<f32>(q.w_right + max(q.r_tr, q.r_br), q.w_bottom + max(q.r_bl, q.r_br)) + 1.0;
    let h0 = clamp(b0 + t0, r0, r1);
    let h1 = clamp(b1 - t1, h0, r1);
    if (k == 0u) { return vec4<f32>(r0.x, r0.y, r1.x, h0.y); }   // top band
    if (k == 1u) { return vec4<f32>(r0.x, h1.y, r1.x, r1.y); }   // bottom band
    if (k == 2u) { return vec4<f32>(r0.x, h0.y, h0.x, h1.y); }   // left band
    return vec4<f32>(h1.x, h0.y, r1.x, h1.y);                    // right band
}

@vertex
fn vs_quad(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    var k = 0u; var corner = vid;
    if (vid >= 4u) {
        let j = vid - 4u;
        let r = j % 6u;
        k = j / 6u + 1u;
        if (r == 0u) { k = k - 1u; corner = 3u; } else if (r == 1u) { corner = 0u; } else { corner = r - 2u; }
    }
    let piece = quad_piece(quads[iid], k);
    let p = mix(piece.xy, piece.zw, unit_corner(corner));
    var o: VOut; o.position = to_clip(p); o.uv = vec2<f32>(0.0); o.inst = iid; return o;
}

// The partial-redraw clear (EncodeFill, drawn without blending): the whole rectangle, never hollow, since its fill may be
// transparent and must still replace every pixel.
@vertex
fn vs_fill(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let q = quads[iid];
    let p = vec2<f32>(q.bx, q.by) + unit_corner(vid) * vec2<f32>(q.bw, q.bh);
    var o: VOut; o.position = to_clip(p); o.uv = vec2<f32>(0.0); o.inst = iid; return o;
}

// Background (Primitives.cs Background) of a quad or path: solid, two-stop gradient in sRGB (1) or Oklab (4), slash pattern (2),
// checkerboard (3). Returns premultiplied color. Origin of patterns = the primitive's bounds top-left; sizes are device px.
struct Bg { kind: u32, angle: f32, c0: vec4<f32>, stop0: f32, c1: vec4<f32>, stop1: f32 }

fn srgb_to_linear(c: vec3<f32>) -> vec3<f32> {
    let x = max(c, vec3<f32>(0.0));
    return select(pow((x + 0.055) / 1.055, vec3<f32>(2.4)), x / 12.92, x <= vec3<f32>(0.04045));
}
fn linear_to_srgb(c: vec3<f32>) -> vec3<f32> {
    let x = max(c, vec3<f32>(0.0));
    return select(1.055 * pow(x, vec3<f32>(1.0 / 2.4)) - 0.055, x * 12.92, x <= vec3<f32>(0.0031308));
}
fn cbrt3(v: vec3<f32>) -> vec3<f32> { return sign(v) * pow(abs(v), vec3<f32>(1.0 / 3.0)); }
// Oklab (Bjorn Ottosson's published linear-sRGB <-> Oklab matrices).
fn srgb_to_oklab(c: vec3<f32>) -> vec3<f32> {
    let l = srgb_to_linear(c);
    let lms = cbrt3(vec3<f32>(
        0.4122214708 * l.r + 0.5363325363 * l.g + 0.0514459929 * l.b,
        0.2119034982 * l.r + 0.6806995451 * l.g + 0.1073969566 * l.b,
        0.0883024619 * l.r + 0.2817188376 * l.g + 0.6299787005 * l.b));
    return vec3<f32>(
        0.2104542553 * lms.x + 0.7936177850 * lms.y - 0.0040720468 * lms.z,
        1.9779984951 * lms.x - 2.4285922050 * lms.y + 0.4505937099 * lms.z,
        0.0259040371 * lms.x + 0.7827717662 * lms.y - 0.8086757660 * lms.z);
}
fn oklab_to_srgb(o: vec3<f32>) -> vec3<f32> {
    var l = o.x + 0.3963377774 * o.y + 0.2158037573 * o.z;
    var m = o.x - 0.1055613458 * o.y - 0.0638541728 * o.z;
    var s = o.x - 0.0894841775 * o.y - 1.2914855480 * o.z;
    l = l * l * l; m = m * m * m; s = s * s * s;
    let lin = vec3<f32>(
        4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
        -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
        -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    return clamp(linear_to_srgb(lin), vec3<f32>(0.0), vec3<f32>(1.0));
}

fn bg_fill(bg: Bg, origin: vec2<f32>, size: vec2<f32>, p: vec2<f32>) -> vec4<f32> {
    if (bg.kind == 0u) { return premultiply(bg.c0); }
    if (bg.kind == 2u) {
        // "/" stripes: lines of constant x + y; Stop0 = stripe width, Stop1 = gap, both along x. ~1 px antialiased edge.
        let h = bg.stop0 + bg.stop1;
        if (h <= 0.0) { return vec4<f32>(0.0); }
        let period = h * 0.70710678;
        let threshold = period * (bg.stop0 / h) * 0.5;
        let u = ((p.x - origin.x) + (p.y - origin.y)) * 0.70710678;
        let m = u - period * floor(u / period);
        let d = min(m, period - m);
        return premultiply(bg.c0) * clamp(threshold - d + 0.5, 0.0, 1.0);
    }
    if (bg.kind == 3u) {
        // Checkerboard: cell = Stop0; Color0 where floor(x/cell) + floor(y/cell) is odd, transparent where even.
        if (bg.stop0 <= 0.0) { return vec4<f32>(0.0); }
        let cell = floor((p - origin) / bg.stop0);
        let odd = (i32(cell.x) + i32(cell.y)) & 1;
        return select(vec4<f32>(0.0), premultiply(bg.c0), odd != 0);
    }
    // Linear gradient (1 = sRGB, 4 = Oklab; unknown kinds also land here and the renderer logs them once).
    // CSS-style angle: 0 deg points to the top (bottom -> top), 90 deg points right (left -> right).
    let a = radians(bg.angle);
    let dir = vec2<f32>(sin(a), -cos(a));
    let span = abs(size.x * dir.x) + abs(size.y * dir.y);
    let center = origin + size * 0.5;
    var t = dot(p - center, dir) / max(span, 1e-4) + 0.5;
    t = clamp((t - bg.stop0) / max(bg.stop1 - bg.stop0, 1e-5), 0.0, 1.0);
    if (bg.kind == 4u) {
        let o = mix(srgb_to_oklab(bg.c0.rgb), srgb_to_oklab(bg.c1.rgb), t);
        return premultiply(vec4<f32>(oklab_to_srgb(o), mix(bg.c0.a, bg.c1.a, t)));
    }
    return mix(premultiply(bg.c0), premultiply(bg.c1), t);
}

fn quad_fill(q: GQuad, p: vec2<f32>) -> vec4<f32> {
    let bg = Bg(q.bg_kind, q.bg_angle, vec4<f32>(q.c0r, q.c0g, q.c0b, q.c0a), q.stop0, vec4<f32>(q.c1r, q.c1g, q.c1b, q.c1a), q.stop1);
    return bg_fill(bg, vec2<f32>(q.bx, q.by), vec2<f32>(q.bw, q.bh), p);
}

@fragment
fn fs_quad(in: VOut) -> @location(0) vec4<f32> {
    let q = quads[in.inst];
    let p = in.position.xy;
    if (clipped(p, vec4<f32>(q.mx, q.my, q.mw, q.mh))) { discard; }
    let origin = vec2<f32>(q.bx, q.by);
    let size = vec2<f32>(q.bw, q.bh);
    let radii = vec4<f32>(q.r_tl, q.r_tr, q.r_br, q.r_bl);
    let coverage = clamp(0.5 - rrect_sdf(p, origin, size, radii), 0.0, 1.0);
    if (coverage <= 0.0) { discard; }
    let fill = quad_fill(q, p);
    let widths = vec4<f32>(q.w_top, q.w_right, q.w_bottom, q.w_left);
    if (all(widths <= vec4<f32>(0.0))) { return fill * coverage; }

    // Inner (content) edge: the outer shape inset by the border widths, inner radii reduced by the adjacent widths.
    let inner_origin = origin + vec2<f32>(q.w_left, q.w_top);
    let inner_size = size - vec2<f32>(q.w_left + q.w_right, q.w_top + q.w_bottom);
    var inner = 0.0;
    if (inner_size.x > 0.0 && inner_size.y > 0.0) {
        let inner_radii = max(vec4<f32>(0.0), radii - vec4<f32>(
            max(q.w_left, q.w_top), max(q.w_right, q.w_top), max(q.w_right, q.w_bottom), max(q.w_left, q.w_bottom)));
        inner = clamp(0.5 - rrect_sdf(p, inner_origin, inner_size, inner_radii), 0.0, 1.0);
    }
    var border = premultiply(vec4<f32>(q.bcr, q.bcg, q.bcb, q.bca));
    if (q.border_style == 1u && inner < 1.0) {
        // Dashed: the nearest edge decides; dash and gap are each 2x that edge's width (min 1 px).
        let d_left = p.x - origin.x;
        let d_right = origin.x + size.x - p.x;
        let d_top = p.y - origin.y;
        let d_bottom = origin.y + size.y - p.y;
        let nearest = min(min(d_left, d_right), min(d_top, d_bottom));
        var w: f32; var along: f32;
        if (nearest == d_top) { w = q.w_top; along = p.x - origin.x; }
        else if (nearest == d_bottom) { w = q.w_bottom; along = p.x - origin.x; }
        else if (nearest == d_left) { w = q.w_left; along = p.y - origin.y; }
        else { w = q.w_right; along = p.y - origin.y; }
        let dash = max(2.0 * w, 1.0);
        if ((along % (2.0 * dash)) >= dash) { border = vec4<f32>(0.0); }
    }
    // The fill extends under the border (background-clip: border-box); the border is composited over it.
    let ring = border + fill * (1.0 - border.a);
    return mix(ring, fill, inner) * coverage;
}

// Gaussian blur of a rounded rectangle: closed form (erf) along x, 6-tap numeric integration along y.
fn erf2(x: vec2<f32>) -> vec2<f32> {
    let s = sign(x);
    let a = abs(x);
    var t = 1.0 + (0.278393 + (0.230389 + 0.078108 * (a * a)) * a) * a;
    t = t * t;
    return s - s / (t * t);
}

fn gauss(x: f32, sigma: f32) -> f32 {
    return exp(-(x * x) / (2.0 * sigma * sigma)) / (2.5066282746 * sigma);
}

fn shadow_row(x: f32, y: f32, sigma: f32, radius: f32, half_size: vec2<f32>) -> f32 {
    let d = min(half_size.y - radius - abs(y), 0.0);
    let extent = half_size.x - radius + sqrt(max(0.0, radius * radius - d * d));
    let v = 0.5 + 0.5 * erf2((vec2<f32>(x) + vec2<f32>(-extent, extent)) * (0.70710678 / sigma));
    return v.y - v.x;
}

@vertex
fn vs_shadow(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let s = shadows[iid];
    let margin = 3.0 * max(s.blur * 0.5, 0.0) + 1.0;
    let origin = vec2<f32>(s.bx, s.by) - vec2<f32>(margin);
    let size = vec2<f32>(s.bw, s.bh) + vec2<f32>(2.0 * margin);
    var o: VOut; o.position = to_clip(origin + unit_corner(vid) * size); o.uv = vec2<f32>(0.0); o.inst = iid; return o;
}

// Coverage of a rounded rect blurred with a Gaussian (sigma = blur / 2); blur ~0 gives the 1 px antialiased hard edge.
fn blurred_rrect(p: vec2<f32>, origin: vec2<f32>, size: vec2<f32>, radii: vec4<f32>, blur: f32) -> f32 {
    let sigma = blur * 0.5;
    if (sigma < 0.05) { return clamp(0.5 - rrect_sdf(p, origin, size, radii), 0.0, 1.0); }
    let half_size = size * 0.5;
    let rel = p - (origin + half_size);
    var r: f32;
    if (rel.x < 0.0) { r = select(radii.w, radii.x, rel.y < 0.0); } else { r = select(radii.z, radii.y, rel.y < 0.0); }
    r = min(r, min(half_size.x, half_size.y));
    let lo = max(rel.y - 3.0 * sigma, -half_size.y);
    let hi = min(rel.y + 3.0 * sigma, half_size.y);
    let step = max(hi - lo, 0.0) / 6.0;
    var alpha = 0.0;
    for (var i = 0; i < 6; i++) {
        let y = lo + step * (f32(i) + 0.5);
        alpha += shadow_row(rel.x, y, sigma, r, half_size) * gauss(rel.y - y, sigma) * step;
    }
    return clamp(alpha, 0.0, 1.0);
}

@fragment
fn fs_shadow(in: VOut) -> @location(0) vec4<f32> {
    let s = shadows[in.inst];
    let p = in.position.xy;
    if (clipped(p, vec4<f32>(s.mx, s.my, s.mw, s.mh))) { discard; }
    let alpha = blurred_rrect(p, vec2<f32>(s.bx, s.by), vec2<f32>(s.bw, s.bh), vec4<f32>(s.r_tl, s.r_tr, s.r_br, s.r_bl), s.blur);
    return premultiply(vec4<f32>(s.cr, s.cg, s.cb, s.ca)) * alpha;
}

// Color x coverage(element rounded rect) x (1 - blurred coverage(hole rounded rect)), clipped to the content mask; drawn over the
// element's bounds only. The hole uses the drop-shadow blur (blurred_rrect), so inset and outset shadows fall off alike.
@vertex
fn vs_inset_shadow(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let s = insets[iid];
    let p = vec2<f32>(s.bx, s.by) + unit_corner(vid) * vec2<f32>(s.bw, s.bh);
    var o: VOut; o.position = to_clip(p); o.uv = vec2<f32>(0.0); o.inst = iid; return o;
}

@fragment
fn fs_inset_shadow(in: VOut) -> @location(0) vec4<f32> {
    let s = insets[in.inst];
    let p = in.position.xy;
    if (clipped(p, vec4<f32>(s.mx, s.my, s.mw, s.mh))) { discard; }
    let element = clamp(0.5 - rrect_sdf(p, vec2<f32>(s.bx, s.by), vec2<f32>(s.bw, s.bh), vec4<f32>(s.r_tl, s.r_tr, s.r_br, s.r_bl)), 0.0, 1.0);
    if (element <= 0.0) { discard; }
    var hole = 0.0;
    if (s.hw > 0.0 && s.hh > 0.0) {
        hole = blurred_rrect(p, vec2<f32>(s.hx, s.hy), vec2<f32>(s.hw, s.hh), vec4<f32>(s.h_tl, s.h_tr, s.h_br, s.h_bl), s.blur);
    }
    return premultiply(vec4<f32>(s.cr, s.cg, s.cb, s.ca)) * (element * (1.0 - hole));
}

@vertex
fn vs_underline(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let u = underlines[iid];
    let p = vec2<f32>(u.bx, u.by) + unit_corner(vid) * vec2<f32>(u.bw, u.bh);
    var o: VOut; o.position = to_clip(p); o.uv = vec2<f32>(0.0); o.inst = iid; return o;
}

@fragment
fn fs_underline(in: VOut) -> @location(0) vec4<f32> {
    let u = underlines[in.inst];
    let p = in.position.xy;
    if (clipped(p, vec4<f32>(u.mx, u.my, u.mw, u.mh))) { discard; }
    let color = premultiply(vec4<f32>(u.cr, u.cg, u.cb, u.ca));
    if (u.wavy == 0u) { return color; }
    // Sine wave centred in the bounds, wavelength 2x the bounds height, stroke = thickness (distance-based AA).
    let half_t = max(u.thickness, 1.0) * 0.5;
    let amplitude = max(u.bh * 0.5 - half_t, 0.0);
    let k = 3.14159265 / max(u.bh, 2.0);
    let x = p.x - u.bx;
    let wave = u.by + u.bh * 0.5 + amplitude * sin(x * k);
    let slope = amplitude * k * cos(x * k);
    let dist = abs(p.y - wave) / sqrt(1.0 + slope * slope);
    let alpha = clamp(half_t + 0.5 - dist, 0.0, 1.0);
    if (alpha <= 0.0) { discard; }
    return color * alpha;
}

// textureSampleLevel (explicit LOD 0) keeps sampling legal after the non-uniform discard; the atlas has one mip level.
@vertex
fn vs_mono(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let s = monos[iid];
    let c = unit_corner(vid);
    var o: VOut;
    o.position = to_clip(vec2<f32>(s.bx, s.by) + c * vec2<f32>(s.bw, s.bh));
    o.uv = vec2<f32>(f32(s.tx), f32(s.ty)) + c * vec2<f32>(f32(s.tw), f32(s.th));
    o.inst = iid;
    return o;
}

@fragment
fn fs_mono(in: VOut) -> @location(0) vec4<f32> {
    let s = monos[in.inst];
    if (clipped(in.position.xy, vec4<f32>(s.mx, s.my, s.mw, s.mh))) { discard; }
    let dims = vec2<f32>(textureDimensions(atlas_texture));
    let coverage = textureSampleLevel(atlas_texture, atlas_sampler, in.uv / dims, 0.0).r;
    return premultiply(vec4<f32>(s.cr, s.cg, s.cb, s.ca)) * coverage;
}

@vertex
fn vs_poly(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let s = polys[iid];
    let c = unit_corner(vid);
    var o: VOut;
    o.position = to_clip(vec2<f32>(s.bx, s.by) + c * vec2<f32>(s.bw, s.bh));
    o.uv = vec2<f32>(f32(s.tx), f32(s.ty)) + c * vec2<f32>(f32(s.tw), f32(s.th));
    o.inst = iid;
    return o;
}

@fragment
fn fs_poly(in: VOut) -> @location(0) vec4<f32> {
    let s = polys[in.inst];
    let p = in.position.xy;
    if (clipped(p, vec4<f32>(s.mx, s.my, s.mw, s.mh))) { discard; }
    let dims = vec2<f32>(textureDimensions(atlas_texture));
    var c = textureSampleLevel(atlas_texture, atlas_sampler, in.uv / dims, 0.0);   // premultiplied (BGRA8 atlas, read as RGBA)
    if (s.grayscale != 0u) {
        let l = dot(c.rgb, vec3<f32>(0.2126, 0.7152, 0.0722));
        c = vec4<f32>(vec3<f32>(l), c.a);
    }
    let edge = clamp(0.5 - rrect_sdf(p, vec2<f32>(s.bx, s.by), vec2<f32>(s.bw, s.bh), vec4<f32>(s.r_tl, s.r_tr, s.r_br, s.r_bl)), 0.0, 1.0);
    return c * (s.opacity * edge);
}

// App-produced images (ISurfaceHost): one texture per surface, bound in group 1 like an atlas page, stretched to the bounds
// with linear filtering, clipped to the content mask and the rounded-corner SDF, multiplied by opacity. One draw per sprite.
@vertex
fn vs_surface(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let s = surfaces[iid];
    let c = unit_corner(vid);
    var o: VOut;
    o.position = to_clip(vec2<f32>(s.bx, s.by) + c * vec2<f32>(s.bw, s.bh));
    o.uv = c;
    o.inst = iid;
    return o;
}

@fragment
fn fs_surface(in: VOut) -> @location(0) vec4<f32> {
    let s = surfaces[in.inst];
    let p = in.position.xy;
    if (clipped(p, vec4<f32>(s.mx, s.my, s.mw, s.mh))) { discard; }
    let cover = clamp(0.5 - rrect_sdf(p, vec2<f32>(s.bx, s.by), vec2<f32>(s.bw, s.bh), vec4<f32>(s.r_tl, s.r_tr, s.r_br, s.r_bl)), 0.0, 1.0) * s.opacity;
    let c = textureSampleLevel(atlas_texture, atlas_sampler, in.uv, 0.0);
    if (s.premultiplied != 0u) { return c * cover; }
    let a = c.a * cover;
    return vec4<f32>(c.rgb * a, a);
}

// Pass 1 (coverage): each path's triangles go into its own region of a 4x MSAA R16Float texture with additive blending, +1 for a
// triangle with (b-a)x(c-a) > 0 in y-down device space and -1 for < 0. Per-sample st interpolation runs the fragment
// per sample; Loop-Blinn: a sample is inside a curve triangle when s^2 - t <= 0 (solid triangles use st = (0, 1)). Scissored to the
// region; globals.viewport holds the coverage texture size in this pass.
struct CovOut {
    @builtin(position) position: vec4<f32>,
    @location(0) @interpolate(perspective, sample) st: vec2<f32>,
    @location(1) @interpolate(flat) winding: f32,
}

@vertex
fn vs_path_cov(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> CovOut {
    let p = paths[iid];
    let base = (vid / 3u) * 3u;
    let a = path_vertices[base];
    let b = path_vertices[base + 1u];
    let c = path_vertices[base + 2u];
    let cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
    let v = path_vertices[vid];
    var o: CovOut;
    o.position = to_clip(vec2<f32>(v.x, v.y) - vec2<f32>(p.dx, p.dy) + vec2<f32>(p.tx, p.ty));
    o.st = vec2<f32>(v.s, v.t);
    o.winding = select(select(0.0, -1.0, cross < 0.0), 1.0, cross > 0.0);
    return o;
}

@fragment
fn fs_path_cov(in: CovOut) -> @location(0) vec4<f32> {
    if (in.st.x * in.st.x - in.st.y > 0.0) { discard; }
    return vec4<f32>(in.winding, 0.0, 0.0, 0.0);
}

// Pass 2 (composite, in paint order): one quad per path over its region; coverage = fraction of the 4 samples with non-zero winding,
// times the Background over the path bounds, clipped to the content mask.
@vertex
fn vs_path(@builtin(vertex_index) vid: u32, @builtin(instance_index) iid: u32) -> VOut {
    let p = paths[iid];
    var o: VOut;
    o.position = to_clip(vec2<f32>(p.dx, p.dy) + unit_corner(vid) * vec2<f32>(p.rw, p.rh));
    o.uv = vec2<f32>(0.0); o.inst = iid;
    return o;
}

@fragment
fn fs_path(in: VOut) -> @location(0) vec4<f32> {
    let p = paths[in.inst];
    let pos = in.position.xy;
    if (clipped(pos, vec4<f32>(p.mx, p.my, p.mw, p.mh))) { discard; }
    let texel = vec2<i32>(floor(pos - vec2<f32>(p.dx, p.dy) + vec2<f32>(p.tx, p.ty)));
    var n = 0.0;
    for (var i = 0; i < 4; i++) {
        if (abs(textureLoad(path_coverage, texel, i).r) > 0.5) { n += 1.0; }
    }
    if (n <= 0.0) { discard; }
    let bg = Bg(p.bg_kind, p.bg_angle, vec4<f32>(p.c0r, p.c0g, p.c0b, p.c0a), p.stop0, vec4<f32>(p.c1r, p.c1g, p.c1b, p.c1a), p.stop1);
    return bg_fill(bg, vec2<f32>(p.bx, p.by), vec2<f32>(p.bw, p.bh), pos) * (n * 0.25);
}
