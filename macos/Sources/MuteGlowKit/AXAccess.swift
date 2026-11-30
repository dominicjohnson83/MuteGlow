import AppKit
import ApplicationServices
import Foundation

/// Accessibility permission helpers. MuteGlow only ever *asks*: the system prompt is shown from an
/// explicit user action, and the user flips the switch in System Settings themselves.
public enum AXAccess {
    public static var isTrusted: Bool { AXIsProcessTrusted() }

    /// Shows the standard macOS "would like to control this computer" prompt (once per launch it is
    /// effective). Returns the current trust state.
    @discardableResult
    public static func requestTrustPrompt() -> Bool {
        let options = ["AXTrustedCheckOptionPrompt" as CFString: kCFBooleanTrue as CFBoolean] as CFDictionary
        return AXIsProcessTrustedWithOptions(options)
    }

    public static let settingsURL = URL(
        string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!

    public static func openSystemSettings() {
        NSWorkspace.shared.open(settingsURL)
    }
}

/// Thin typed wrappers over the C Accessibility API. All reads are best-effort and return nil on error.
enum AX {
    static func value(_ element: AXUIElement, _ attribute: String) -> CFTypeRef? {
        var out: CFTypeRef?
        let error = AXUIElementCopyAttributeValue(element, attribute as CFString, &out)
        return error == .success ? out : nil
    }

    static func string(_ element: AXUIElement, _ attribute: String) -> String? {
        value(element, attribute) as? String
    }

    static func bool(_ element: AXUIElement, _ attribute: String) -> Bool? {
        value(element, attribute) as? Bool
    }

    static func elements(_ element: AXUIElement, _ attribute: String) -> [AXUIElement] {
        (value(element, attribute) as? [AXUIElement]) ?? []
    }

    /// Like `elements`, but tells "genuinely none" apart from "could not be read" (timeout, busy,
    /// vanished element, or an app that does not implement the API). An unreadable list must never be
    /// mistaken for an empty one. With `strict`, a missing attribute is also "could not be read": the
    /// app's window list always exists, so its absence means we are not really seeing the app.
    static func elementsChecked(
        _ element: AXUIElement, _ attribute: String, strict: Bool = false
    ) -> (items: [AXUIElement], complete: Bool) {
        var out: CFTypeRef?
        switch AXUIElementCopyAttributeValue(element, attribute as CFString, &out) {
        case .success:
            guard let items = out as? [AXUIElement] else { return ([], out == nil) }
            return (items, true)
        case .noValue:
            return ([], true)
        case .attributeUnsupported, .illegalArgument:
            return ([], !strict)
        default:
            return ([], false)
        }
    }

    /// A string attribute, with `readable == false` when the read itself failed (as opposed to the
    /// attribute simply not existing on this element).
    static func stringChecked(_ element: AXUIElement, _ attribute: String) -> (value: String?, readable: Bool) {
        var out: CFTypeRef?
        switch AXUIElementCopyAttributeValue(element, attribute as CFString, &out) {
        case .success: return (out as? String, true)
        case .noValue, .attributeUnsupported, .illegalArgument: return (nil, true)
        default: return (nil, false)
        }
    }

    /// Reads several attributes in one round trip. Entries for failed attributes are nil.
    static func multiple(_ element: AXUIElement, _ attributes: [String]) -> [CFTypeRef?] {
        multipleChecked(element, attributes).values
    }

    /// Like `multiple`; `ok` is false when the whole read failed (individual unsupported attributes are normal).
    static func multipleChecked(_ element: AXUIElement, _ attributes: [String]) -> (values: [CFTypeRef?], ok: Bool) {
        var out: CFArray?
        let error = AXUIElementCopyMultipleAttributeValues(
            element, attributes as CFArray, AXCopyMultipleAttributeOptions(rawValue: 0), &out)
        guard error == .success, let array = out as? [Any], array.count == attributes.count else {
            return (Array(repeating: nil, count: attributes.count), false)
        }
        return decodeMultiple(array)
    }

    /// Failed attributes come back as an AXValue of type .axError. "Not there" (unsupported, no value)
    /// is normal; any other error means the read itself failed, so the whole read is reported not ok
    /// rather than letting the missing value look like an absent control.
    static func decodeMultiple(_ array: [Any]) -> (values: [CFTypeRef?], ok: Bool) {
        var ok = true
        let values: [CFTypeRef?] = array.map { item in
            let object = item as AnyObject
            guard CFGetTypeID(object) == AXValueGetTypeID() else { return object }
            let value = object as! AXValue
            guard AXValueGetType(value) == .axError else { return object }
            var code = AXError.success
            if AXValueGetValue(value, .axError, &code) {
                switch code {
                case .attributeUnsupported, .noValue, .illegalArgument: break
                default: ok = false
                }
            } else {
                ok = false
            }
            return nil
        }
        return (values, ok)
    }

    static func frame(_ element: AXUIElement) -> CGRect? {
        guard let positionRef = value(element, kAXPositionAttribute),
              let sizeRef = value(element, kAXSizeAttribute),
              CFGetTypeID(positionRef) == AXValueGetTypeID(),
              CFGetTypeID(sizeRef) == AXValueGetTypeID()
        else { return nil }
        var point = CGPoint.zero
        var size = CGSize.zero
        guard AXValueGetValue(positionRef as! AXValue, .cgPoint, &point),
              AXValueGetValue(sizeRef as! AXValue, .cgSize, &size)
        else { return nil }
        return CGRect(origin: point, size: size)
    }

    static func identifier(for element: AXUIElement) -> String {
        "w\(CFHash(element))"
    }
}
