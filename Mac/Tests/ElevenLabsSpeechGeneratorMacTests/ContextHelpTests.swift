import AppKit
import XCTest
@testable import ElevenLabsSpeechGeneratorMac

final class ContextHelpTests: XCTestCase {

    @MainActor func testCommandBackspaceEditsOnlyThePreviousWordOrSelection() {
        let app = NSApplication.shared
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 300, height: 150),
                              styleMask: [.titled], backing: .buffered, defer: false)
        let editor = TabAwareTextView(frame: window.contentView!.bounds)
        window.contentView?.addSubview(editor)
        window.makeFirstResponder(editor)
        ContextHelp.shared.install(openManual: {})
        defer { ContextHelp.shared.stop(); window.orderOut(nil) }
        let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command,
            timestamp: 0, windowNumber: window.windowNumber, context: nil, characters: "\u{7f}",
            charactersIgnoringModifiers: "\u{7f}", isARepeat: false, keyCode: 51)!
        editor.allowsUndo = true
        editor.string = "One, two\nthree four!"
        editor.setSelectedRange(NSRange(location: 19, length: 0))
        app.sendEvent(event)
        XCTAssertEqual(editor.string, "One, two\nthree !")
        editor.undoManager?.undo()
        XCTAssertEqual(editor.string, "One, two\nthree four!")
        editor.setSelectedRange(NSRange(location: 3, length: 6))
        app.sendEvent(event)
        XCTAssertEqual(editor.string, "Onethree four!")
        editor.setSelectedRange(NSRange(location: 0, length: 0))
        app.sendEvent(event)
        XCTAssertEqual(editor.string, "Onethree four!")
        editor.isEditable = false
        editor.setSelectedRange(NSRange(location: 3, length: 4))
        app.sendEvent(event)
        XCTAssertEqual(editor.string, "Onethree four!")
        let field = NSTextField(string: "first second")
        window.contentView?.addSubview(field)
        XCTAssertTrue(window.makeFirstResponder(field))
        let fieldEditor = field.currentEditor() as? NSTextView
        fieldEditor?.setSelectedRange(NSRange(location: 12, length: 0))
        app.sendEvent(event)
        XCTAssertEqual(fieldEditor?.string, "first ")
    }

    @MainActor func testRenameFieldHelp() {
        let text = ContextHelp.description(title: "New voice name", hint: nil)
        XCTAssertTrue(text.contains("voice ID"))
        XCTAssertTrue(text.contains("samples"))
        let clone = ContextHelp.description(title: "Voice name", hint: nil)
        XCTAssertTrue(clone.contains("new cloned voice"))
        XCTAssertFalse(clone.contains("Renaming"))
    }
    @MainActor func testApplicationAccessibilityFocusGetter() {
        let app = NSApplication.shared
        XCTAssertTrue(app.responds(to: NSSelectorFromString("accessibilityFocusedUIElement")))
        _ = FocusedHelpContent.accessibilityFocus()
    }
    @MainActor func testFocusedFieldNeverExposesValue() {
        _ = NSApplication.shared
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 400, height: 240), styleMask: [.titled], backing: .buffered, defer: false)
        let field = NSSecureTextField(string: "private-value-not-help")
        field.setAccessibilityLabel("API key")
        field.setAccessibilityHelp("Enter your own ElevenLabs API key.")
        window.contentView?.addSubview(field)
        window.makeFirstResponder(field)
        defer { window.orderOut(nil) }
        let content = FocusedHelpContent.capture(in: window)
        XCTAssertEqual(content.title, "API key")
        XCTAssertTrue(content.instructions.contains("private credential"))
        XCTAssertFalse(content.instructions.contains(field.stringValue))
    }
    @MainActor func testReadableHelpKeyboardAndClose() {
        _ = NSApplication.shared
        let panel = ContextHelp.makePanel(FocusedHelpContent(title: "Model", instructions: "Choose a model.", restoreView: nil))
        defer { panel.orderOut(nil) }
        let editor = panel.initialFirstResponder as! TabAwareTextView
        XCTAssertFalse(editor.isEditable)
        XCTAssertTrue(editor.isSelectable)
        XCTAssertEqual(editor.accessibilityLabel(), "Model help")
        XCTAssertTrue((editor.accessibilityHelp() ?? "").isEmpty)
        XCTAssertEqual(editor.string, "Choose a model.")
        XCTAssertEqual((editor.nextKeyView as? NSButton)?.title, "Open Manual")
        XCTAssertEqual((editor.nextKeyView?.nextKeyView as? NSButton)?.title, "Close")
        XCTAssertTrue(editor.nextKeyView?.nextKeyView?.nextKeyView === editor)
        var closed = 0
        panel.finish = { closed += 1 }
        panel.cancelOperation(nil); panel.performClose(nil)
        XCTAssertEqual(closed, 2)
    }
}
