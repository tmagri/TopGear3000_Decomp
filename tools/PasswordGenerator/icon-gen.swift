// Tg3kPassword icon generator — renders a 🏁 racing-flag emoji on the same blue
// gradient RomPatcherCs uses, into every iconutil size, then runs iconutil.
//   swift icon-gen.swift Tg3kPassword.iconset && iconutil -c icns Tg3kPassword.iconset -o Tg3kPassword.icns
import Foundation
import CoreGraphics
import CoreText
import ImageIO
import UniformTypeIdentifiers
import AppKit

let outDir = URL(fileURLWithPath: CommandLine.arguments[1])
try? FileManager.default.createDirectory(at: outDir, withIntermediateDirectories: true)

func makeCtx(_ px: Int) -> CGContext {
    let c = CGContext(data: nil, width: px, height: px, bitsPerComponent: 8,
                      bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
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

func drawIcon(_ px: Int) -> CGContext {
    let S = CGFloat(px)
    let ctx = makeCtx(px)

    // rounded-square background, blue gradient matching the app's buttons
    let radius = S * 0.2237
    ctx.saveGState()
    let path = CGPath(roundedRect: CGRect(x: 0, y: 0, width: S, height: S),
                      cornerWidth: radius, cornerHeight: radius, transform: nil)
    ctx.addPath(path)
    ctx.clip()
    let space = CGColorSpace(name: CGColorSpace.sRGB)!
    let c1 = CGColor(colorSpace: space, components: [0x3F/255.0, 0x6D/255.0, 0xB5/255.0, 1.0])!
    let c2 = CGColor(colorSpace: space, components: [0x1B/255.0, 0x2B/255.0, 0x45/255.0, 1.0])!
    let grad = CGGradient(colorsSpace: space, colors: [c1, c2] as CFArray, locations: [0, 1])!
    ctx.drawLinearGradient(grad, start: CGPoint(x: 0, y: S), end: CGPoint(x: 0, y: 0), options: [])
    ctx.restoreGState()

    // emoji (checkered flag)
    let fontSize = S * 0.62
    let font = CTFontCreateWithName("AppleColorEmoji" as CFString, fontSize, nil)
    let attr = NSAttributedString(string: "\u{1F3C1}", attributes: [.font: font])
    let line = CTLineCreateWithAttributedString(attr)
    var asc: CGFloat = 0, desc: CGFloat = 0, lead: CGFloat = 0
    let w = CGFloat(CTLineGetTypographicBounds(line, &asc, &desc, &lead))
    let h = asc + desc

    let content = S * 0.80
    let scale = min(content / w, content / h)
    ctx.saveGState()
    if px >= 64 {
        ctx.setShadow(offset: CGSize(width: 0, height: -S * 0.015), blur: S * 0.03,
                      color: CGColor(srgbRed: 0, green: 0, blue: 0, alpha: 0.35))
    }
    ctx.translateBy(x: (S - w * scale) / 2, y: (S - h * scale) / 2 - desc * scale)
    ctx.scaleBy(x: scale, y: scale)
    CTLineDraw(line, ctx)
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
