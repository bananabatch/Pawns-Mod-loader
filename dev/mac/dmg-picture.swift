// Draws the background of the .dmg's window: where to drag the app, and how to get past macOS's first warning.
//   dmg-picture <file.tiff>
import Cocoa

let wide = 660.0, high = 452.0, icons = 150.0   // icons: how far down the middle of the two icons is
let ink = NSColor(white: 0.13, alpha: 1), soft = NSColor(white: 0.36, alpha: 1)

func say(_ text: String, _ y: Double, _ size: Double, _ weight: NSFont.Weight, _ colour: NSColor, x: Double? = nil) {
    // **bold** parts, everything else plain
    let line = NSMutableAttributedString()
    for (i, part) in text.components(separatedBy: "**").enumerated() {
        line.append(NSAttributedString(string: part, attributes: [.font: NSFont.systemFont(ofSize: size, weight: i % 2 == 1 ? .semibold : weight), .foregroundColor: i % 2 == 1 ? ink : colour]))
    }
    precondition(line.size().width < (x == nil ? wide - 40 : wide - 40 - x! - 12), "too wide: \(text)")
    line.draw(at: NSPoint(x: x ?? (wide - line.size().width) / 2, y: high - y - line.size().height))
}

func picture(_ scale: Double) -> NSBitmapImageRep {
    let image = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(wide * scale), pixelsHigh: Int(high * scale), bitsPerSample: 8, samplesPerPixel: 4,
                                 hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    image.size = NSSize(width: wide, height: high)
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: image)
    NSColor(white: 0.965, alpha: 1).setFill(); NSRect(x: 0, y: 0, width: wide, height: high).fill()

    say("Drag Pawns Mod Loader onto Applications", 26, 17, .semibold, ink)
    let arrow = NSBezierPath(); let y = high - icons
    arrow.move(to: NSPoint(x: 272, y: y)); arrow.line(to: NSPoint(x: 386, y: y))
    arrow.move(to: NSPoint(x: 368, y: y + 16)); arrow.line(to: NSPoint(x: 387, y: y)); arrow.line(to: NSPoint(x: 368, y: y - 16))
    arrow.lineWidth = 5; arrow.lineCapStyle = .round; arrow.lineJoinStyle = .round
    NSColor(white: 0.62, alpha: 1).setStroke(); arrow.stroke()

    let box = NSBezierPath(roundedRect: NSRect(x: 40, y: 22, width: wide - 80, height: 168), xRadius: 12, yRadius: 12)
    NSColor.white.setFill(); box.fill(); NSColor(white: 0.86, alpha: 1).setStroke(); box.lineWidth = 1; box.stroke()
    let top = high - 190 + 14
    say("macOS stops it the first time", top, 14, .semibold, ink, x: 62)
    for (i, step) in ["1.  Open it from Applications. macOS says no: choose **Done**, not Move to Trash.",
                      "2.  Open **System Settings**, **Privacy & Security**, scroll down, choose **Open Anyway**.",
                      "3.  macOS asks again: **Open Anyway** once more, then your Mac's password.",
                      "On macOS 13 or 14: hold Control, click the app, choose **Open**, then **Open** again."].enumerated() {
        say(step, top + 27 + Double(i) * 26, 13, .regular, soft, x: 62)
    }
    NSGraphicsContext.restoreGraphicsState()
    return image
}

// Both sizes in one file: the Finder takes the sharp one on a Retina screen.
let file = NSBitmapImageRep.representationOfImageReps(in: [picture(1), picture(2)], using: .tiff, properties: [.compressionMethod: NSBitmapImageRep.TIFFCompression.lzw.rawValue])!
try! file.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
