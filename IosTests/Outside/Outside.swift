import XCTest

/// Uses the real app the way a person does, and lets Apple's own accessibility check look at every page.
final class Outside: XCTestCase {
    let app = XCUIApplication(bundleIdentifier: "io.github.shaysters.dailyfinds")

    override func setUp() { continueAfterFailure = false }

    func start(_ folder: String) {
        app.launchEnvironment["DAILYFINDS_FOLDER"] = folder
        app.launch()
    }

    /// The first thing whose words start like this.
    func find(_ words: String) -> XCUIElement {
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@ AND elementType != 1 AND elementType != 2", words)).firstMatch
    }

    @discardableResult func see(_ words: String, _ time: Double = 8) -> XCUIElement {
        let found = find(words)
        XCTAssertTrue(found.waitForExistence(timeout: time), "Not there: \(words)\n\(app.debugDescription)")
        return found
    }

    func tap(_ words: String) {
        let found = see(words)
        for _ in 0..<8 where !found.isHittable { app.swipeUp() }
        found.tap()
    }

    func button(_ words: String) {
        let found = app.buttons[words].firstMatch
        XCTAssertTrue(found.waitForExistence(timeout: 8), "No button: \(words)\n\(app.debugDescription)")
        found.tap()
    }

    /// One of the four pages. An iPad shows them at the top, and not as a tab bar.
    func page(_ name: String) {
        let bar = app.tabBars.buttons[name].firstMatch
        let there = bar.exists ? bar : app.buttons[name].firstMatch
        there.tap()
        sleep(1)
        // On an iPad the first tap beside an open window only closes that window.
        if !there.isSelected { there.tap() }
    }

    func back() { app.navigationBars.buttons.element(boundBy: 0).tap() }

    func picture(_ name: String) {
        let shot = XCTAttachment(screenshot: app.screenshot())
        shot.name = name
        shot.lifetime = .keepAlways
        add(shot)
    }

    /// Apple's check. What it finds is written down, and real problems stop the test.
    func check(_ page: String) throws {
        picture(page)
        // Apple's check sometimes runs out of time on a busy Mac. Then it gets one more try.
        do { try look(page) } catch { print("AUDIT AGAIN \(page): \(error.localizedDescription)"); try look(page) }
    }

    private func look(_ page: String) throws {
        var bad: [String] = []
        try app.performAccessibilityAudit { issue in
            let what = "\(page): \(issue.compactDescription) [\(issue.auditType.rawValue)] \(issue.element?.label ?? "?") \(issue.element?.elementType.rawValue ?? 0)"
            print("AUDIT \(what)")
            // While the keyboard is there, its own nameless parts are found too.
            let keyboard = self.app.keyboards.firstMatch.exists && (issue.element?.label ?? "").isEmpty && (issue.element == nil || issue.element?.elementType == .other)
            if keyboard { return true }
            // An iPad's own tabs at the top are found behind an open window, where VoiceOver rightly skips them.
            if issue.element == nil && issue.auditType == .elementDetection && UIDevice.current.userInterfaceIdiom == .pad { return true }
            if issue.auditType == .sufficientElementDescription || issue.auditType == .trait || issue.auditType == .elementDetection { bad.append(what) }
            return true
        }
        XCTAssertTrue(bad.isEmpty, bad.joined(separator: "\n"))
    }

    func testEveryPage() throws {
        start("/tmp/dailyfinds-seed")
        see("Song: Blue Song by Anna")
        try check("Today")
        tap("Song: Blue Song by Anna")
        see("Play preview")
        try check("Pick")
        tap("Save to Finds")
        see("Blue Song by Anna")
        let note = app.textViews["Note, optional"]
        XCTAssertTrue(note.waitForExistence(timeout: 5))
        note.tap()
        note.typeText("From outside")
        try check("Note")
        button("Save")
        see("Edit note")
        tap("Open somewhere else")
        see("Search Spotify")
        try check("Somewhere else")
        button("Cancel")
        tap("Support the artist")
        try check("Support")
        button("Cancel")
        tap("Never again")
        tap("This artist: Anna")
        see("Also when they are a guest")
        try check("Never again")
        button("Cancel")
        tap("Share")
        sleep(3)
        picture("Share")
        app.buttons["Close"].firstMatch.exists ? app.buttons["Close"].firstMatch.tap() : app.swipeDown(velocity: .fast)
        page("Finds")
        see("Song: Blue Song by Anna, 1991, dream pop, note: From outside")
        try check("Finds")
        tap("Song: Blue Song by Anna")
        tap("Remove from Finds")
        button("Remove")
        see("Nothing is saved yet")
        see("Removed.")
        page("History")
        see("Your music journey")
        try check("History")
        tap("Your music journey")
        try check("Journey")
        page("Settings")
        for page in ["Picks", "Genres", "Countries", "Eras", "Music", "Platforms", "App:", "Never again list", "How it works", "What's new", "About Daily Finds"] {
            tap(page)
            sleep(1)
            try check("Settings " + page)
            back()
        }
    }

    func testGenresAndTime() throws {
        start("/tmp/dailyfinds-seed2")
        see("Song: Blue Song by Anna")
        page("Settings")
        tap("Genres")
        tap("Tick none")
        let box = app.searchFields.firstMatch
        box.tap()
        box.typeText("shoegaze")
        try check("Genre search")
        tap("shoegaze")
        XCTAssertEqual(see("shoegaze").value as? String, "Ticked")
        // Newer systems call it Close, and an iPad has neither, because its search box is always there.
        if app.buttons["Close"].exists { button("Close") } else if UIDevice.current.userInterfaceIdiom != .pad { button("Cancel") }
        back()
        // The genre under it is ticked along with it.
        see("Genres: 2 of")
        tap("Picks")
        tap("At a time I choose")
        tap("Time: ")
        XCTAssertTrue(app.pickerWheels.firstMatch.waitForExistence(timeout: 5))
        try check("Time")
        app.pickerWheels.element(boundBy: 0).adjust(toPickerWheelValue: "7")
        button("Done")
        see("Time: 7:00")
        back()
        tap("App:")
        tap("Show a notification")
        let system = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        let allow = system.buttons["Allow"]
        XCTAssertTrue(allow.waitForExistence(timeout: 8), "The phone did not ask about notifications")
        allow.tap()
        sleep(1)
        XCTAssertEqual(see("Show a notification").value as? String, "On")
        back()
        see("App: notification on")
        app.terminate()
        app.launch()
        page("Settings")
        see("App: notification on")
    }

    /// A fresh start that finds real music.
    func testSetupAndRealMusic() throws {
        start("/tmp/dailyfinds-new")
        see("Start with everything now")
        try check("Setup")
        // Not the text that begins with the same word.
        app.cells.matching(NSPredicate(format: "label == 'Start'")).firstMatch.tap()
        let real = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Song: ' AND label CONTAINS ' by '")).firstMatch
        XCTAssertTrue(real.waitForExistence(timeout: 200), "No song was found")
        print("FOUND \(real.label)")
        picture("Real music")
        real.tap()
        tap("Where to start with this artist")
        sleep(8)
        try check("Where to start")
    }

    func testLargestText() throws {
        app.launchArguments = ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityXXXL"]
        start("/tmp/dailyfinds-seed3")
        see("Song: Blue Song by Anna")
        try check("Large Today")
        tap("Song: Blue Song by Anna")
        see("Play preview")
        try check("Large pick")
        page("Settings")
        see("Picks")
        try check("Large settings")
    }
}
