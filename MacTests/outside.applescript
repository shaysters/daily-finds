-- Reads the windows of Daily Finds from outside, through the Mac's accessibility service, which VoiceOver also uses.
on named(part)
	tell application "System Events"
		set said to role of part
		try
			set said to said & " | " & (description of part)
		end try
		try
			if (title of part) is not missing value then set said to said & " | title: " & (title of part)
		end try
		try
			if (value of part) is not missing value then set said to said & " | value: " & (value of part as text)
		end try
	end tell
	return said
end named

on run arguments
	set found to ""
	tell application "System Events"
		set app_ to first process whose bundle identifier is "io.github.shaysters.dailyfinds"
		set frontmost of app_ to true
		delay 1
		if (count of arguments) > 0 then
			set pages to tab group 1 of window 1 of app_
			click (first radio button of pages whose title is (item 1 of arguments))
			delay 1
		end if
		set found to "Focus: " & my named(value of attribute "AXFocusedUIElement" of app_) & linefeed
		set most to 0
		repeat with part in (entire contents of window 1 of app_)
			set found to found & "   " & my named(part) & linefeed
			set most to most + 1
			if most > 60 then exit repeat
		end repeat
	end tell
	return found
end run
