// A finger for the virtual iPhone (tools/ci/virtual_iphone.py, DECISIONS 184). The tools around Apple's simulator start an
// app and take its picture, but do not touch it; a UI test may. This one does what it is told, one file for each thing to
// do and one for each answer, until it is told to end. A virtual iPhone reads and writes the Mac's own files.
import UIKit
import XCTest

final class Finger: XCTestCase {
    @MainActor
    func testWalk() throws {
        continueAfterFailure = true
        let told = ProcessInfo.processInfo.environment
        let folder = try XCTUnwrap(told["FINGER"])
        let game = try XCTUnwrap(told["GAME"])
        let waits = Finger.waitForNothing() ? "waits for nothing" : "waits until the game stands still"
        XCUIDevice.shared.orientation = .landscapeLeft
        for n in 0... {
            let file = "\(folder)/\(n)"
            while !FileManager.default.fileExists(atPath: file + ".do") { Finger.wait(0.05) }
            let words = try String(contentsOfFile: file + ".do", encoding: .utf8).components(separatedBy: "\t")
            if words[0] == "end" { return }
            let said = words[0] == "hello" ? "iOS \(UIDevice.current.systemVersion), and the finger \(waits)"
                                           : act(words, XCUIApplication(bundleIdentifier: game))
            try said.write(toFile: file + ".done", atomically: true, encoding: .utf8)
        }
    }

    @MainActor
    private func act(_ words: [String], _ game: XCUIApplication) -> String {
        func number(_ i: Int) -> Double { i < words.count ? Double(words[i]) ?? 0 : 0 }
        // Somebody else has started the game. A test touches only what it holds, and takes hold of it like this.
        if ["press", "drag", "pinch", "tap", "parts"].contains(words[0]), game.state != .runningForeground { game.activate() }
        func place(_ i: Int) -> XCUICoordinate {
            game.coordinate(withNormalizedOffset: CGVector(dx: number(i), dy: number(i + 1)))
        }
        switch words[0] {
        case "press": // x, y, seconds. It moves a little before it goes up, as every finger does on glass (DECISIONS 197)
            place(1).press(forDuration: number(3), thenDragTo: place(1).withOffset(CGVector(dx: 2, dy: 1)))
            return "pressed"
        case "drag": // from x, y to x, y, and seconds to stay there
            place(1).press(forDuration: 0.1, thenDragTo: place(3), withVelocity: .slow, thenHoldForDuration: max(number(5), 0.1))
            return "dragged"
        case "pinch": // two fingers at once towards each other, from the corners of the part of this name
            let part = game.descendants(matching: .any)[words[1]].firstMatch
            guard part.exists else { return "no \(words[1])" }
            part.pinch(withScale: 0.4, velocity: -0.6)
            return "pinched in \(part.frame)"
        case "turn": // the phone: "upright", or on its side
            XCUIDevice.shared.orientation = words[1] == "upright" ? .portrait : .landscapeLeft
            return "turned"
        case "answer": // the phone's own question: seconds to wait for it, and what may be answered, best first
            let question = XCUIApplication(bundleIdentifier: "com.apple.springboard").alerts.firstMatch
            guard question.waitForExistence(timeout: number(1)) else { return "no question" }
            Thread.sleep(forTimeInterval: 1) // until it has come up
            let text = question.staticTexts.allElementsBoundByIndex.map(\.label).joined(separator: " / ")
            for answer in words.dropFirst(2) where question.buttons[answer].exists {
                question.buttons[answer].tap()
                return "\(answer), to: \(text)"
            }
            let buttons = question.buttons.allElementsBoundByIndex.map(\.label).joined(separator: ", ")
            return "no answer, to: \(text) (\(buttons))"
        case "tap": // the first of these that is there, by name, among what the phone shows over the game
            for name in words.dropFirst(1) {
                let part = game.descendants(matching: .any)[name].firstMatch
                if part.exists {
                    part.tap()
                    return name
                }
            }
            return "none of them"
        case "parts": // what the phone knows of what is on the screen
            return game.debugDescription
        case "keyboard":
            return game.keyboards.firstMatch.exists ? "up" : "none"
        case "type": // in place of what stands in the field, key by key: typeText looks for a field, and a game shows it none
            // The first time it comes up, an iPhone explains it on top of it, a moment after the keys are there.
            let read = game.buttons["Continue"].firstMatch
            if read.waitForExistence(timeout: 5) {
                read.tap()
                Finger.wait(1)
            }
            let keys = game.keyboards.firstMatch
            for name in Array(repeating: "delete", count: 12) + words[1].map({ String($0) }) + ["return"] {
                let key = keys.descendants(matching: .any).matching(NSPredicate(format: "label ==[c] %@", name)).firstMatch
                guard key.exists else { return "as far as \(name), a key it does not have" }
                key.tap()
            }
            return "on its keys"
        case "home":
            XCUIDevice.shared.press(.home)
            for _ in 0..<200 where game.state == .runningForeground { Finger.wait(0.1) }
            return game.state == .runningForeground ? "pressed, and the game is still in front" : "pressed"
        case "back": // to the game, which runs on: as a tap on its icon
            game.activate()
            return "in front"
        case "state":
            return String(game.state.rawValue)
        default:
            return "cannot do that"
        }
    }

    /// Waits as a test does: what the phone has to say, such as that an app has left the screen, comes in meanwhile.
    private static func wait(_ seconds: Double) {
        let until = Date(timeIntervalSinceNow: seconds)
        RunLoop.current.run(until: until)
        Thread.sleep(until: until)
    }

    /// A UI test waits before and after every touch until the app has nothing to do. A game always has.
    private static func waitForNothing() -> Bool {
        let app: AnyClass? = NSClassFromString("XCUIApplicationProcess")
        let early: @convention(block) (AnyObject, Bool, Bool) -> Bool = { _, _, _ in true }
        let late: @convention(block) (AnyObject, Bool) -> Bool = { _, _ in true }
        var found = false
        if let wait = class_getInstanceMethod(app, NSSelectorFromString("waitForQuiescenceIncludingAnimationsIdle:isPreEvent:")) {
            method_setImplementation(wait, imp_implementationWithBlock(early))
            found = true
        }
        if let wait = class_getInstanceMethod(app, NSSelectorFromString("waitForQuiescenceIncludingAnimationsIdle:")) {
            method_setImplementation(wait, imp_implementationWithBlock(late))
            found = true
        }
        return found
    }
}
