// Presses buttons and menu items of an app by what they are called, the way VoiceOver does. For testing the manager.
//   press <app name> press <name>       the first enabled button, switch, row or menu item called that
//   press <app name> in <row> <name>    the same, but beside the text <row>
//   press <app name> has <text>         is this text on the screen? (exit code)
//   press <app name> tree               everything there is
import Cocoa

let args = CommandLine.arguments
guard args.count > 2, let app = NSWorkspace.shared.runningApplications.first(where: { $0.localizedName == args[1] }) else { print("not running"); exit(2) }
let root = AXUIElementCreateApplication(app.processIdentifier)

func get(_ e: AXUIElement, _ name: String) -> AnyObject? {
    var value: AnyObject?
    return AXUIElementCopyAttributeValue(e, name as CFString, &value) == .success ? value : nil
}
func children(_ e: AXUIElement) -> [AXUIElement] { get(e, kAXChildrenAttribute) as? [AXUIElement] ?? [] }
func texts(_ e: AXUIElement) -> [String] {
    [kAXTitleAttribute, kAXDescriptionAttribute, kAXValueAttribute, kAXHelpAttribute].compactMap { get(e, $0) as? String }.filter { !$0.isEmpty }
}
func actions(_ e: AXUIElement) -> [String] {
    var names: CFArray?
    return AXUIElementCopyActionNames(e, &names) == .success ? names as? [String] ?? [] : []
}
/// Depth first; stops when the visitor says it found something.
@discardableResult func walk(_ e: AXUIElement, _ depth: Int = 0, _ visit: (AXUIElement, Int) -> Bool) -> Bool {
    if visit(e, depth) { return true }
    return depth < 40 && children(e).contains { walk($0, depth + 1, visit) }
}
func press(_ from: AXUIElement, _ name: String) -> Bool {
    walk(from) { e, _ in
        guard texts(e).contains(name), get(e, kAXEnabledAttribute) as? Bool ?? true else { return false }
        if actions(e).contains(kAXPressAction) {
            // A button that opens a question only answers once the question is gone, so no answer in time is fine too.
            let result = AXUIElementPerformAction(e, kAXPressAction as CFString)
            if result == .success || result == .cannotComplete { return true }
        }
        var up: AXUIElement? = e   // a text in a list: choose its row
        while let one = up {
            if get(one, kAXRoleAttribute) as? String == kAXRowRole { return AXUIElementSetAttributeValue(one, kAXSelectedAttribute as CFString, kCFBooleanTrue) == .success }
            up = get(one, kAXParentAttribute).map { $0 as! AXUIElement }
        }
        return false
    }
}

switch args[2] {
case "press":
    let ok = press(root, args[3]); print(ok ? "pressed \(args[3])" : "NOT FOUND: \(args[3])"); exit(ok ? 0 : 1)
case "in":
    var ok = false
    walk(root) { e, _ in
        guard texts(e).contains(where: { $0.contains(args[3]) }) else { return false }
        var up: AXUIElement? = e
        for _ in 0..<5 { if let one = up { if press(one, args[4]) { ok = true; return true }; up = get(one, kAXParentAttribute).map { $0 as! AXUIElement } } }
        return false
    }
    print(ok ? "pressed \(args[4]) of \(args[3])" : "NOT FOUND: \(args[4]) of \(args[3])"); exit(ok ? 0 : 1)
case "has":
    let ok = walk(root) { e, _ in texts(e).contains { $0.contains(args[3]) } }; print((ok ? "there: " : "MISSING: ") + args[3]); exit(ok ? 0 : 1)
default:
    walk(root) { e, depth in
        let role = get(e, kAXRoleAttribute) as? String ?? "?"
        if role != "AXMenuItem" || depth < 4 { print(String(repeating: "  ", count: depth) + role, texts(e).map { "\"\($0.prefix(90))\"" }.joined(separator: " | ")) }
        return false
    }
}
