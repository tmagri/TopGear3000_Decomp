// Tg3kPassword icon generator — original artwork, no game assets.
// A night-time racing scene: starry sky, neon horizon glow, city skyline,
// converging road, an original rear-view sports-car silhouette with glowing
// tail lights, and "TOP GEAR 3000 / PASSWORD" set in Russo One (SIL OFL 1.1,
// bundled at Assets/RussoOne-Regular.ttf).
//   swift icon-gen.swift Tg3kPassword.iconset && iconutil -c icns Tg3kPassword.iconset -o Tg3kPassword.icns
import Foundation
import CoreGraphics
import CoreText
import ImageIO
import UniformTypeIdentifiers
import AppKit

let outDir = URL(fileURLWithPath: CommandLine.arguments[1])
try? FileManager.default.createDirectory(at: outDir, withIntermediateDirectories: true)

// ---- font -------------------------------------------------------------------
let scriptDir = URL(fileURLWithPath: CommandLine.arguments[0]).deletingLastPathComponent()
let fontURL = URL(fileURLWithPath: "Assets/RussoOne-Regular.ttf", relativeTo: scriptDir.path == "." ? URL(fileURLWithPath: FileManager.default.currentDirectoryPath) : scriptDir).absoluteURL
CTFontManagerRegisterFontsForURL(fontURL as CFURL, .process, nil)
let fontName = "RussoOne-Regular"

let space = CGColorSpace(name: CGColorSpace.sRGB)!
func col(_ hex: UInt32, _ a: CGFloat = 1) -> CGColor {
    CGColor(colorSpace: space, components: [CGFloat((hex >> 16) & 255) / 255,
                                            CGFloat((hex >> 8) & 255) / 255,
                                            CGFloat(hex & 255) / 255, a])!
}
func grad(_ cs: [UInt32], _ locs: [CGFloat]? = nil) -> CGGradient {
    CGGradient(colorsSpace: space, colors: cs.map { col($0) } as CFArray, locations: locs)!
}

func makeCtx(_ px: Int) -> CGContext {
    let c = CGContext(data: nil, width: px, height: px, bitsPerComponent: 8,
                      bytesPerRow: 0, space: space,
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    c.interpolationQuality = .high
    return c
}

func save(_ ctx: CGContext, _ name: String) {
    let img = ctx.makeImage()!
    let dest = CGImageDestinationCreateWithURL(outDir.appendingPathComponent(name) as CFURL,
                                              UTType.png.identifier as CFString, 1, nil)!
    CGImageDestinationAddImage(dest, img, nil)
    CGImageDestinationFinalize(dest)
}

// deterministic pseudo-random so every size shows the same stars
struct LCG { var s: UInt64
    mutating func next() -> CGFloat {
        s = s &* 6364136223846793005 &+ 1442695040888963407
        return CGFloat((s >> 33) & 0xFFFFFF) / CGFloat(0xFFFFFF)
    }
}

func poly(_ ctx: CGContext, _ pts: [(CGFloat, CGFloat)], _ ox: CGFloat, _ oy: CGFloat, _ u: CGFloat) {
    ctx.beginPath()
    for (i, p) in pts.enumerated() {
        let pt = CGPoint(x: ox + p.0 * u, y: oy + p.1 * u)
        if i == 0 { ctx.move(to: pt) } else { ctx.addLine(to: pt) }
    }
    ctx.closePath()
}

// ---- text -------------------------------------------------------------------
/// Draws one centred line of Russo One fitted to `width`, gold/cyan gradient fill
/// with a dark outline and glow. `baseline` is the y of the text baseline.
func drawTitle(_ ctx: CGContext, _ text: String, S: CGFloat, width: CGFloat, baseline: CGFloat,
               top: UInt32, bottom: UInt32, kern: CGFloat = 0, outline: CGFloat) {
    func line(_ size: CGFloat) -> CTLine {
        let font = CTFontCreateWithName(fontName as CFString, size, nil)
        let attr = NSAttributedString(string: text, attributes: [.font: font, .kern: kern * size / 100])
        return CTLineCreateWithAttributedString(attr)
    }
    var asc: CGFloat = 0, desc: CGFloat = 0, lead: CGFloat = 0
    let w100 = CGFloat(CTLineGetTypographicBounds(line(100), &asc, &desc, &lead))
    let size = 100 * width / w100
    let l = line(size)
    let w = CGFloat(CTLineGetTypographicBounds(l, &asc, &desc, &lead))
    let x = (S - w) / 2
    ctx.saveGState()
    ctx.textMatrix = .identity
    // glow + outline
    ctx.setShadow(offset: .zero, blur: S * 0.025, color: col(top, 0.55))
    ctx.setTextDrawingMode(.fillStroke)
    ctx.setLineJoin(.round)
    ctx.setLineWidth(outline)
    ctx.setStrokeColor(col(0x05060f))
    ctx.setFillColor(col(0x05060f))
    ctx.textPosition = CGPoint(x: x, y: baseline)
    CTLineDraw(l, ctx)
    ctx.restoreGState()
    // gradient fill clipped to the glyphs
    ctx.saveGState()
    ctx.textMatrix = .identity
    ctx.setTextDrawingMode(.clip)
    ctx.textPosition = CGPoint(x: x, y: baseline)
    CTLineDraw(l, ctx)
    ctx.drawLinearGradient(grad([top, bottom]),
                           start: CGPoint(x: 0, y: baseline + asc * 0.95),
                           end: CGPoint(x: 0, y: baseline - desc * 0.2), options: [])
    ctx.restoreGState()
}

// ---- icon -------------------------------------------------------------------
func drawIcon(_ px: Int) -> CGContext {
    let S = CGFloat(px)
    let ctx = makeCtx(px)
    let H = S * 0.44                       // horizon y (CG origin = bottom-left)

    // rounded-square clip
    ctx.saveGState()
    ctx.addPath(CGPath(roundedRect: CGRect(x: 0, y: 0, width: S, height: S),
                       cornerWidth: S * 0.2237, cornerHeight: S * 0.2237, transform: nil))
    ctx.clip()

    // night sky
    ctx.drawLinearGradient(grad([0x03040f, 0x0b0b2b, 0x2a1450, 0x6a2a74], [0, 0.45, 0.8, 1]),
                           start: CGPoint(x: 0, y: S), end: CGPoint(x: 0, y: H), options: [])
    // ground
    ctx.setFillColor(col(0x07070f))
    ctx.fill(CGRect(x: 0, y: 0, width: S, height: H))

    // stars
    var rng = LCG(s: 20261219)
    let nStars = px >= 64 ? 70 : 20
    for _ in 0..<nStars {
        let x = rng.next() * S, y = H + rng.next() * (S - H)
        let r = (0.4 + rng.next() * 1.3) * max(1, S / 512)
        ctx.setFillColor(col(0xffffff, 0.35 + 0.65 * rng.next()))
        ctx.fillEllipse(in: CGRect(x: x - r, y: y - r, width: r * 2, height: r * 2))
    }

    // horizon glow
    ctx.saveGState()
    ctx.clip(to: CGRect(x: 0, y: H - S * 0.02, width: S, height: S * 0.5))
    let glow = CGGradient(colorsSpace: space,
                          colors: [col(0xff3fa4, 0.75), col(0x7a2bd6, 0.35), col(0x7a2bd6, 0)] as CFArray,
                          locations: [0, 0.45, 1])!
    ctx.drawRadialGradient(glow, startCenter: CGPoint(x: S / 2, y: H), startRadius: 0,
                           endCenter: CGPoint(x: S / 2, y: H), endRadius: S * 0.55, options: [])
    ctx.restoreGState()

    // skyline
    var sk = LCG(s: 77)
    var x: CGFloat = -S * 0.02
    while x < S {
        let bw = S * (0.035 + 0.04 * sk.next())
        let bh = S * (0.03 + 0.10 * sk.next())
        let dist = abs(x + bw / 2 - S / 2) / (S / 2)          // keep the road gap open
        let h = bh * (0.35 + 0.65 * min(1, dist * 1.6))
        if dist > 0.07 {
            ctx.setFillColor(col(0x090a1f))
            ctx.fill(CGRect(x: x, y: H, width: bw, height: h))
            if px >= 128 {
                ctx.setFillColor(col(0xffd36b, 0.8))
                var wy = H + S * 0.012
                while wy < H + h - S * 0.01 {
                    var wx = x + S * 0.008
                    while wx < x + bw - S * 0.012 {
                        if sk.next() > 0.55 { ctx.fill(CGRect(x: wx, y: wy, width: S * 0.006, height: S * 0.009)) }
                        wx += S * 0.014
                    }
                    wy += S * 0.02
                }
            }
        }
        x += bw + S * 0.004
    }

    // road
    let vx = S / 2
    ctx.beginPath()
    ctx.move(to: CGPoint(x: -S * 0.30, y: 0))
    ctx.addLine(to: CGPoint(x: S * 1.30, y: 0))
    ctx.addLine(to: CGPoint(x: vx + S * 0.018, y: H))
    ctx.addLine(to: CGPoint(x: vx - S * 0.018, y: H))
    ctx.closePath()
    ctx.saveGState()
    ctx.clip()
    ctx.drawLinearGradient(grad([0x15152a, 0x0a0a16]), start: CGPoint(x: 0, y: H), end: CGPoint(x: 0, y: 0), options: [])
    ctx.restoreGState()
    // edge lines (gold) and dashed centre line
    func roadX(_ y: CGFloat, _ halfAtBottom: CGFloat) -> CGFloat { halfAtBottom * (1 - y / H) + S * 0.018 * (y / H) }
    for side: CGFloat in [-1, 1] {
        ctx.setStrokeColor(col(0xe8b341, 0.9))
        ctx.setLineWidth(max(1, S * 0.008))
        ctx.move(to: CGPoint(x: vx + side * roadX(0, S * 0.80), y: 0))
        ctx.addLine(to: CGPoint(x: vx + side * S * 0.018, y: H))
        ctx.strokePath()
    }
    let r: CGFloat = 0.68
    for i in 0..<9 {
        let y0 = H * (1 - pow(r, CGFloat(i))), y1 = H * (1 - pow(r, CGFloat(i) + 0.45))
        let w0 = S * 0.016 * (1 - y0 / H) + S * 0.0015, w1 = S * 0.016 * (1 - y1 / H) + S * 0.0015
        ctx.setFillColor(col(0xf2f2ff, 0.85))
        ctx.beginPath()
        ctx.move(to: CGPoint(x: vx - w0, y: y0)); ctx.addLine(to: CGPoint(x: vx + w0, y: y0))
        ctx.addLine(to: CGPoint(x: vx + w1, y: y1)); ctx.addLine(to: CGPoint(x: vx - w1, y: y1))
        ctx.closePath(); ctx.fillPath()
    }

    // ---- original rear-view sports car (own vector art) ----
    let W = S * 0.56, u = W / 100, ox = (S - W) / 2, oy = S * 0.045
    // ground shadow + tail-light road glow
    ctx.setFillColor(col(0x000000, 0.55))
    ctx.fillEllipse(in: CGRect(x: ox - 4 * u, y: oy - 3 * u, width: 108 * u, height: 9 * u))
    ctx.saveGState()
    ctx.setShadow(offset: .zero, blur: 14 * u, color: col(0xff1e3c, 0.9))
    ctx.setFillColor(col(0xff2b3d, 0.0))
    ctx.restoreGState()
    // wheels
    ctx.setFillColor(col(0x050509))
    for wx: CGFloat in [1, 83] {
        ctx.addPath(CGPath(roundedRect: CGRect(x: ox + wx * u, y: oy, width: 16 * u, height: 19 * u),
                           cornerWidth: 4 * u, cornerHeight: 4 * u, transform: nil))
        ctx.fillPath()
    }
    // lower body
    ctx.saveGState()
    poly(ctx, [(6, 8), (94, 8), (99, 22), (97, 35), (86, 41), (14, 41), (3, 35), (1, 22)], ox, oy, u)
    ctx.clip()
    ctx.drawLinearGradient(grad([0x3a4270, 0x1a1d3a, 0x0c0d1f]),
                           start: CGPoint(x: 0, y: oy + 41 * u), end: CGPoint(x: 0, y: oy + 8 * u), options: [])
    ctx.restoreGState()
    // cabin
    poly(ctx, [(21, 40), (30, 59), (70, 59), (79, 40)], ox, oy, u)
    ctx.setFillColor(col(0x15182f)); ctx.fillPath()
    poly(ctx, [(27, 43), (33, 56), (67, 56), (73, 43)], ox, oy, u)
    ctx.setFillColor(col(0x2a3a6e, 0.9)); ctx.fillPath()
    // rear spoiler
    ctx.setFillColor(col(0x0c0d1f))
    ctx.fill(CGRect(x: ox + 23 * u, y: oy + 41 * u, width: 3 * u, height: 20 * u))
    ctx.fill(CGRect(x: ox + 74 * u, y: oy + 41 * u, width: 3 * u, height: 20 * u))
    poly(ctx, [(4, 60), (96, 60), (93, 66), (7, 66)], ox, oy, u)
    ctx.setFillColor(col(0x232850)); ctx.fillPath()
    // roof / body highlight
    ctx.setStrokeColor(col(0x8fa0ff, 0.55)); ctx.setLineWidth(max(1, u * 0.9))
    ctx.move(to: CGPoint(x: ox + 5 * u, y: oy + 36 * u)); ctx.addLine(to: CGPoint(x: ox + 14 * u, y: oy + 40.5 * u))
    ctx.addLine(to: CGPoint(x: ox + 86 * u, y: oy + 40.5 * u)); ctx.addLine(to: CGPoint(x: ox + 95 * u, y: oy + 36 * u))
    ctx.strokePath()
    // exhausts
    ctx.setFillColor(col(0x707890))
    for ex: CGFloat in [33, 67] { ctx.fillEllipse(in: CGRect(x: ox + (ex - 3.2) * u, y: oy + 7 * u, width: 6.4 * u, height: 6.4 * u)) }
    // glowing tail lights
    ctx.saveGState()
    ctx.setShadow(offset: .zero, blur: 10 * u, color: col(0xff1e3c))
    ctx.setFillColor(col(0xff3a4f))
    for tx: CGFloat in [5, 69] {
        ctx.addPath(CGPath(roundedRect: CGRect(x: ox + tx * u, y: oy + 25 * u, width: 26 * u, height: 6 * u),
                           cornerWidth: 2 * u, cornerHeight: 2 * u, transform: nil))
        ctx.fillPath()
    }
    ctx.fill(CGRect(x: ox + 33 * u, y: oy + 27.5 * u, width: 34 * u, height: 1.8 * u))
    ctx.restoreGState()

    // ---- titles ----
    if px >= 32 {
        drawTitle(ctx, "TOP GEAR 3000", S: S, width: S * 0.86, baseline: S * 0.745,
                  top: 0xffe27a, bottom: 0xd9861f, outline: max(1.2, S * 0.012))
    }
    if px >= 64 {
        drawTitle(ctx, "PASSWORD", S: S, width: S * 0.66, baseline: S * 0.625,
                  top: 0xb9f2ff, bottom: 0x3aa8ff, kern: 6, outline: max(1, S * 0.008))
    }

    // subtle inner edge so the tile reads on light docks
    ctx.restoreGState()
    ctx.saveGState()
    ctx.addPath(CGPath(roundedRect: CGRect(x: 0, y: 0, width: S, height: S).insetBy(dx: 0.5, dy: 0.5),
                       cornerWidth: S * 0.2237, cornerHeight: S * 0.2237, transform: nil))
    ctx.setStrokeColor(col(0xffffff, 0.12)); ctx.setLineWidth(1); ctx.strokePath()
    ctx.restoreGState()
    return ctx
}

let sizes: [(Int, String)] = [
    (16, "icon_16x16.png"), (32, "icon_16x16@2x.png"),
    (32, "icon_32x32.png"), (64, "icon_32x32@2x.png"),
    (128, "icon_128x128.png"), (256, "icon_128x128@2x.png"),
    (256, "icon_256x256.png"), (512, "icon_256x256@2x.png"),
    (512, "icon_512x512.png"), (1024, "icon_512x512@2x.png"),
]
for (px, name) in sizes {
    save(drawIcon(px), name)
}
print("wrote \(sizes.count) PNGs to \(outDir.path)")
