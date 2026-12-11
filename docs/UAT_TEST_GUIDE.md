# QGo UAT Test Guide

**System:** QGo, Smart Branch Queue & Customer Flow Management System (Universiti Malaya, in collaboration with Public Bank Berhad)

QGo has three kinds of users: **customers** (mobile app), **staff** (web, one teller per counter) and **branch managers** (web). This guide checks that each use case (UC) in the project proposal works. Test IDs show the UC they cover, for example `B1` tests UC-1.

## 1. What you need

| Item | Where |
|---|---|
| Customer app (Android APK) | Install the `.apk` the project owner sent you. Allow "install from unknown sources" if asked. |
| Staff / manager web | https://qgo.eastasia.cloudapp.azure.com (Chrome, desktop) |
| Customer account | Register yourself in the app (test A1). |
| Staff account | `staff<N>.<BranchCode>@qgo.test`, N = 1 to 8. The owner gives you the password and your branch. |
| Manager account | The owner gives you the login and password. |
| Phone | Android, Location on, internet on. |

Use only the UAT environment. The data is test data and may be reset.

## 2. Before you start

- **Email codes:** registration sends a 6-digit code to your email. Check spam too. If it does not arrive in 2 minutes, tell the project owner (A1 is then Blocked).
- **Booking window:** this week and next week only. A slot is 30 minutes.
- **Check-in:** only on the day of the appointment. To test it, book a slot **later today** (past slots cannot be booked). The distance check is turned off in UAT, so you can check in from anywhere.
- **Walk-in tickets:** limited to 3 per device in 10 minutes. This is expected.
- A counter opens only when a teller is assigned to it. One teller sits at one counter.
- Several tests need **two people**: one as customer, one as staff or manager.

## 3. How to record results

For each test mark **Pass**, **Fail**, **Blocked** (could not run) or **Missing** (the feature is not there). Add the time, branch and a screenshot for every Fail or Missing.

### A. Accounts and access (supports every module)

| ID | Steps | Expected | Result |
|---|---|---|---|
| A1 | Register in the app with a real email, enter the 6-digit code. | Account created, signed in. | |
| A2 | Sign in with a wrong password. | "Incorrect email or password." | |
| A3 | Sign in with an email that is not registered. | The same message as A2. | |
| A4 | Sign in with the correct password. Sign out. | Home opens. Sign out works. | |
| A5 | Open Profile. Open Settings, then Help & FAQ. Look at Language. | Settings shows your name, email, phone and whether Location and Notifications are on. Help & FAQ lists questions that open when tapped. Language shows English only. | |
| A6 | Register and type a wrong 6-digit code. | A clear error. You can try again. | |
| A7 | Register and ask for the code again. | A new code arrives. | |
| A8 | Edit your name and phone in Profile. Close the app fully and open it again. | The saved name and phone are still shown. | |
| A9 | Have an active ticket or booking. Sign out and sign in again. | The ticket or booking is still there. | |

### B. Branch Discovery (UC-1 to UC-6)

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| B1 | UC-1 | Open Home and the Booking tab. | All available branches are listed with name and basic info. | |
| B2 | UC-2 | Allow Location. Look at the branch list and the map. | Each branch shows its distance from you. Distances look reasonable. | |
| B3 | UC-3 | Sort or filter the branch list by distance, by waiting time, and by service. | The list reorders or narrows each time. Searching a name that does not exist shows an empty or "not found" result. | |
| B4 | UC-4 | Open a branch and look at each service. | Each service shows an estimated waiting time. | |
| B5 | UC-5 | Open a branch detail page. | Address, operating hours and services are shown and correct. | |
| B6 | UC-6 | Save a branch. Open Saved branches. Remove it. | Branch appears in Saved, then disappears after removing. | |

### C. Queue Booking (UC-7 to UC-12)

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| C1 | UC-7 | Start a booking and pick a branch. | Branch is selected and carried to the next step. | |
| C2 | UC-8 | Pick a service (for example Deposit, Account Opening). | Service is selected. Only services the branch offers are shown. | |
| C3 | UC-9 | Pick a time slot and confirm. | Booking confirmed with a time slot. | |
| C4 | UC-9 | Try a past slot, or a day the branch is closed. | Not possible, or a clear error. | |
| C5 | UC-9 | Cancel a booking. | The booking is cancelled and the slot is free again for others. | |
| C6 | UC-10 | Ask the owner which service has 1 online place per slot. Book it once. | A second customer sees that slot as full. | |
| C7 | UC-11 | **Two testers:** both try to book the **last place of the same slot** at the same moment. | Only one succeeds. The other sees "Online capacity for this slot is full." Full slots cannot be booked. | |
| C8 | UC-12 | After booking, open the Queue tab. | A queue number (ticket) is shown. | |
| C9 | UC-12 | Take a walk-in ticket at `/walk-in` (or branch QR). | Ticket number shown. After 3 tickets in 10 minutes from one phone, further tickets are refused. | |

### D. Real-Time Queue Monitoring (UC-13 to UC-15)

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| D1 | UC-13 | Check in (you can do this from anywhere in UAT). Watch the queue page while staff calls tickets. | The page shows the number now being served. | |
| D2 | UC-14 | Same page, with 2 or more other customers waiting. | It shows how many are ahead of you and your position. | |
| D3 | UC-15 | Staff serves and finishes several customers. | Your waiting time and position update without reopening the app. | |
| D4 | NFR | When staff presses Call next, time how long your screen takes to change. | Within about 5 seconds. | |

### E. Smart Notification (UC-16, UC-17)

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| E1 | UC-16 | Book and check in. Put the app in the background. Let the queue move until you are close. | A push notification tells you your number is approaching. Tapping it opens the queue page. | |
| E2 | UC-16 | Open the Notifications screen. | Notifications are listed. Unread can be marked read. | |
| E3 | UC-17 | Check in, then do not go to the counter. Staff presses Called, then Missed (or the time window passes). | The ticket is marked Missed (or cancelled) and you are told. | |

### F. Staff & Counter Management (UC-18 to UC-21) — staff web

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| F1 | UC-18 | Sign in as staff. | Staff dashboard shows live queue information and performance numbers for your branch. A wrong password shows "Incorrect email or password." and no demo credentials are visible on the login page. | |
| F2 | UC-19 | Press Call next, then Start service, then End service. | Statuses change one by one. Customer is notified. Counter is free again. | |
| F3 | UC-19 | Call a ticket, then Skip / mark Missed. | Ticket leaves the queue. | |
| F4 | UC-20 | Look at the waiting list and counters. | Waiting customers with service type, and the customer being served at each counter, are shown. | |
| F5 | UC-21 | Change your counter availability (open / pause / close). | Status changes. A closed counter is not used to call tickets. | |
| F6 | NFR | Leave the page open for 30 minutes. | It keeps updating. No sign-in loop. | |

### G. Administration (UC-22 to UC-27) — manager web

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| G1 | UC-22 | Sign in as manager. | Dashboard shows queue status, customer traffic, waiting times and counter activity for the branch. | |
| G2 | UC-23 | Open the dashboard and analytics. | Branch occupancy and crowd level are shown. Analytics (for example peak hours, waiting times) load without errors. | |
| G3 | UC-24 | Change slot capacity (online and walk-in). Book until a slot is full. | The slot closes automatically when it reaches capacity. | |
| G4 | UC-25 | Assign services to a counter and a teller to that counter. | The counter shows the services. The active counters per service are visible. | |
| G5 | UC-25 | Save the counter setup as the **default**. Change the counters. Press "Apply default now". | Counters return to the saved default. | |
| G6 | UC-25 | On a new day, when the branch opens. | The default is applied once automatically, unless counters were already arranged that day. | |
| G7 | UC-27 | **Manager + teller.** Keep only counter 1 Active. As teller, issue Deposit walk-in tickets one at a time and do not call them. After each ticket, refresh the manager dashboard. | Alerts appear and get stronger. Blue (early warning, may not appear): a crowd is expected soon. Yellow at about 4 waiting per counter. Red at about 8 waiting. Each alert names the service and the number waiting. | |
| G8 | UC-26 | Open any evaluation or report view for the system. | Data loads. Tell us what is shown. | |
| G9 | UC-22 | Add a branch closure for a day. | Customers cannot book that day. | |
| G10 | UC-27 | With customers waiting, set every counter to Closed. | A red alert says no counter serves the service. | |
| G11 | UC-27 | On an alert with a suggestion (for example "Open counter 4"), click the button. | The counter changes. After refresh the alert gets weaker or disappears. | |
| G12 | UC-25 | Change which services a counter handles. Refresh the dashboard. | The lanes and alerts match the new setup. | |
| G13 | UC-26 | After testing, compare the analytics numbers with what you did (tickets served, missed). | The numbers match what happened today. Note any difference. Past days may show simulated demo data. | |

### H. AI and Prediction Analytics Engine (UC-28 to UC-31)

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| H1 | UC-28 | Open the queue page for a service with people waiting. Compare with the actual wait. | A waiting time is shown and is reasonable. | |
| H2 | UC-29 | Add or remove people from the queue. Keep watching. | The prediction changes within a minute or so. | |
| H3 | UC-30 | Home: look at the "Recommended for you" card. Before you pick a service it asks you to choose one. Tap a service chip. | A branch is recommended with the drive time (car icon) and one line "Waiting ≈ N min on arrival". It loads in a few seconds. Turning Location off shows "Turn on location to include travel time." | |
| H4 | UC-30 | Tap "Book here" on the recommendation. | The booking flow opens for that branch. | |
| H5 | UC-31 | As staff or manager, look at the queue per service. | A predicted waiting time is shown for each service queue. | |
| H6 | UC-30 | Tap three different services on the recommendation card. | The recommended branch or wait changes in a way that makes sense for each service. | |
| H7 | UC-30 | **With a manager:** close every counter that serves one service at the nearest branch. Pick that service on the card. | That branch is not recommended. Another branch is. | |
| H8 | UC-30 | In the last 30 minutes before closing, look at the card. | A branch that you cannot reach and finish at before closing is not recommended. | |
| H9 | UC-29 | **With a teller:** add tickets for a service at the recommended branch. Reopen the card. | The waiting time for that branch goes up. | |
| H10 | UC-28 | Take 5 tickets over the day. For each, write the predicted wait and the real wait in Comment. | The predicted and real waits are close. Tell us when they are far apart. | |

### I. Non-functional checks

| ID | Check | Steps | Expected | Result |
|---|---|---|---|---|
| I1 | RBAC | As a customer, try to open the staff web. As staff, open `/manager`. | Access is refused or functions are unavailable. | |
| I2 | JWT | Sign out, then use the browser Back button. | You are not shown protected data. | |
| I3 | Real-time | See D4. | Within about 5 seconds. | |
| I4 | Stability | Turn the internet off during an action, then back on. | Clear error, no crash, app recovers. | |
| I5 | Usability | Use the app for the main flow with no help. | Screens are consistent and understandable. Note anything confusing or cut off. | |
| I6 | Load | **Several testers at the same time**, all using the system for 10 minutes. | The app and web stay responsive. Note any slow screen and the time. | |
| I7 | Permissions | Turn Location off. Use Home, booking and queue. | Everything still works. Only travel time and distance are missing. | |
| I8 | Two devices | Sign in to the same customer account on two phones. Cancel a booking on one. | The other phone shows the change after a refresh. | |
| I9 | Speed | Open the app after it has been idle. Note how long Home takes to show branches and the recommendation. | Home loads in a few seconds. Tell us the time if it is longer than 10 seconds. | |

### J. Mixed situations: different customers, services and walk-ins

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| J1 | Mixed | **Customer + teller.** Two customers take walk-in tickets for different services (for example Deposit and Account Opening) at the same time. Staff calls next. | Each ticket is called by a counter that serves its service. Neither blocks the other. | |
| J2 | Mixed | Pick a service that no Active counter serves. | A clear message that no counter is open for it, or no wait is shown. The manager sees a red alert. Write down exactly what you saw. | |
| J3 | Mixed | **Two customers.** One books Deposit and one books Account Opening for the same slot. | Both bookings succeed. | |
| J4 | Mixed | One customer holds tickets for two different services. | Both show in the Queue tab and each updates on its own. | |
| J5 | Mixed | A counter serves several services. Put waiting tickets for two of them. Staff presses Call next. | One ticket is called. The screen shows its service. No error. | |
| J6 | Mixed | One walk-in and one checked-in booking wait for the same service. Staff calls next. | Write down who is called first. The order should make sense to a customer. | |
| J7 | Mixed | Book a slot later today and check in early. | The ticket waits and is not called until close to the slot time. The status makes this clear. | |
| J8 | Mixed | **Staff.** Issue a walk-in ticket for a customer who has no phone. | The ticket appears in the list and can be called. | |
| J9 | Mixed | Take a walk-in ticket by scanning the Walk-in QR code with a second device. | The ticket is created for that branch. | |
| J10 | Mixed | **Staff.** Issue a walk-in for a service your counter does not serve. | The page tells you another counter serves it. The ticket is still created. | |
| J11 | Mixed | Compare a very busy queue (10 or more waiting) with a quiet one. | Waiting times and position match what you see. | |

### K. Time and status edge cases

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| K1 | UC-17 | Get called, then do not go to the counter. After the Missed status, try to book or take a new ticket. | The old ticket is Missed. You can take a new one. | |
| K2 | UC-17 | Book a slot later today and never check in. Wait until the slot ends. | The booking becomes No-show and is no longer your current ticket. | |
| K3 | UC-9 | Try to check in to a booking on a different day. | Refused, with a message that check-in is only on the day of the appointment. | |
| K4 | UC-9 | Outside opening hours (or on Saturday or Sunday), open the app. | The branch shows as closed. Walk-in tickets and today's bookings are not possible. | |
| K5 | UC-9 | Keep tickets waiting until the branch closes. | After counters close, the tickets are not served. Write down what you see. | |
| K6 | UC-9 | **Next day.** Open the app. | Yesterday's unfinished ticket or booking is not shown as today's current ticket. | |
| K7 | UC-9 | Cancel a booking after you have checked in. | The booking is cancelled and leaves the queue, or a clear message explains why not. | |
| K8 | UC-13 | Be called, then close and reopen the app. | The ticket still shows the correct status. | |

### L. Teller edge cases

| ID | UC | Steps | Expected | Result |
|---|---|---|---|---|
| L1 | UC-19 | Press Call next when nobody is waiting for your counter's services. | A clear message, not an error. | |
| L2 | UC-21 | Set your counter to Break while you are serving someone. | The counter shows Break. Write down whether you can still finish the current ticket. | |
| L3 | UC-19 | **Two tellers** at two counters that serve the same service press Call next at the same moment. | No ticket is called twice. Each teller gets a different ticket. | |
| L4 | UC-18 | Wait for tickets in services your counter does not serve. | The empty queue says customers are waiting in services served by other counters. | |
| L5 | UC-19 | Open the Walk-in QR page. | A QR code for the branch is shown. | |
| L6 | UC-21 | Close your counter while a ticket is Called. | Write down what happens to the ticket. | |

## 4. Known limitations (do not report as new)

- The predicted wait can be too low (for example 0 min) when people ahead have booked online but have **not checked in yet**. They are counted only after check-in.
- The "must be near the branch to check in" rule is switched off in UAT, so it is not tested here.
- Analytics for past days contains simulated demo data. Today's numbers are real.
- Install the newest app version from the project owner. Older versions show an older recommendation card.
- Rows that say "write down what you see" ask for an observation. Mark Pass if it behaves reasonably, and describe it in Comment.

## 5. How to report a problem

Send one message per problem to the project owner with:

1. Test ID (for example C7) and a short title.
2. Account, branch, service, and the **time** it happened.
3. What you did, what you expected, what happened.
4. A screenshot or screen recording.
5. Phone model and Android version (app), or browser (web).
6. Severity: **Blocker** (cannot continue), **Major** (wrong result), **Minor** (cosmetic).

## 6. Sign-off

| Tester | Role tested | Date | Passed | Failed | Blocked | Missing | Notes |
|---|---|---|---|---|---|---|---|
| | | | | | | | |
