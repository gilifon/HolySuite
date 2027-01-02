# Google Drive Sync

Google Drive Sync keeps your log the same on all your computers. Each computer sends its changes to a folder called "HolyLogger Sync" in your Google Drive, and picks up the changes made on your other computers. Your profiles go too: see **Profiles on all your computers** in the Profile chapter.

Changes made on one computer reach the others within a few minutes. HolyLogger can see only the files it makes in that folder, nothing else in your Google Drive.

## Turning it on

1. Open **File > Google Drive Sync**. You can also click the cloud at the top right of the main window, or the **Database not synced** button in the Log Manager.
2. Click **Sign in with Google**.

![The first question: click Sign in with Google](sync-sign-in.png)

3. Your web browser opens on Google's page. Choose your Google account and allow HolyLogger to keep its files in your Google Drive.
4. Back in HolyLogger, a message says **Signed in as** and your email address.

![Signed in: this computer now uses Google Drive Sync](sync-signed-in.png)

## The cloud at the top

The cloud at the top right of the main window, just left of the green share button, shows how sync is doing:

![Where the cloud is: top right, next to the share button](sync-cloud-place.png)

![The four colours of the cloud](sync-cloud.png)

- **Blue, turning round:** syncing now. The cloud turns while HolyLogger sends your new QSOs to Google Drive, or gets the QSOs of your other computers. It also turns when HolyLogger starts, until it first reaches Google Drive. The short check every minute does not make it turn. The first time, with a big log, this can take a long time. Leave HolyLogger open.
- **Green with a tick:** all done, synced.
- **Orange with "!":** signed in, but Google Drive cannot be reached right now. Your changes wait on this computer and are sent when Google Drive is back.
- **Red with an X:** not synced. The log is only on this computer.

Hold the mouse over the cloud to read more. Click it to open Google Drive Sync.

## Adding another computer

1. Install HolyLogger on the other computer.
2. Sign in there with the same Google account, as in "Turning it on".

Each computer sends all its logs to Google Drive once, and reads the logs of all your other computers. After a few minutes every computer has the same logs and QSOs.

- **Logs with the same name become one log.** "Main Log" on one computer and "Main Log" on another are joined.
- **A QSO that is on both computers is kept once:** same callsign, date, band, mode and minute.

If the new computer has no QSOs yet, HolyLogger says: **Your log from Google Drive will now be put on this computer. The log on this computer is kept as a backup.** Click **OK**, and HolyLogger restarts with your log. This is faster than reading all the logs one by one. **Cancel** signs this computer out again, and nothing is changed on it.

## If you have no Gmail address

You do not need Gmail. You can make a free Google account with the email address you already have, for example a Yahoo or Outlook address, or the one from your internet provider.

1. Open https://accounts.google.com/signin in your web browser.
2. Click **Create account**, then choose **For my personal use**.
3. Fill in your name and the other details Google asks for.
4. Click **Use your existing email**.
5. Type your email address and click **Next**.
6. Google sends a code to that email address. Type the code and click **Next**.
7. Choose a password and finish the steps on the screen.

Now sign in to Google Drive Sync with this account, as in "Turning it on".

Google Drive Sync works only with Google Drive. Dropbox, OneDrive and other services cannot be used for it.

## Turning it off

Open **File > Google Drive Sync** and click **Sign out**. This computer stops sending its changes to Google Drive. Your log stays on this computer.

# CW Decoder

The CW Decoder listens to the sound your radio sends the computer over the USB cable, and writes what it hears. For it to work, three things must be right: the radio must send the sound, Windows must record it loudly enough, and HolyLogger must listen to the right device.

## Checking the sound in HolyLogger

Open **Options > General** and look at the **Input Device** box.

- **Listen to:** choose the radio's sound device. It is usually called "USB Audio CODEC".
- The bar and the word beside it show the sound arriving now: **Good**, **Too weak**, **Too loud** or **No sound**.
- **Windows recording level** opens Windows' recording devices. Choose the radio's device, then **Properties**, then **Levels**, and raise or lower the level until the word says **Good**.
- **Set the radio for CW decoding** sets the radio's own sound settings for you, on every Icom and Kenwood radio below. A window shows what will be changed. Nothing is sent before you press **OK**, and afterwards it shows whether the radio took each setting.

To see your own sending in the decoder, the radio must also send its side tone to the computer. HolyLogger turns this on by itself on the IC-7610, IC-7300, IC-7300MK2, IC-705, IC-9700 and IC-7760 when the CW Decoder opens.

## Radio settings for the sound

These are the radio's own menu items for the sound it sends the computer, with the names your radio's manual uses.

### Icom IC-7610

**MENU > SET > Connectors > USB AF/IF Output**

- **Output Select:** AF. On IF the radio sends a signal the decoder cannot read.
- **AF Output Level:** the level of the sound to the computer (50% from the factory).
- **AF SQL:** OFF (Open). When ON, the sound stops whenever the squelch is closed.
- **AF Beep/Speech... Output:** ON, to see your own sending. It adds the radio's beeps and voice to the sound too.

### Icom IC-7300

**MENU > SET > Connectors**

- **ACC/USB Output Select:** AF.
- **ACC/USB AF Output Level:** the level of the sound to the computer (50% from the factory).
- **ACC/USB AF SQL:** OFF (OPEN).
- **ACC/USB AF Beep/Speech... Output:** ON. The manual says it adds beeps and speech; it does not say whether it adds the side tone.

### Icom IC-7300MK2

**MENU > SET > Connectors > USB AF/IF Output**

- **Output Select:** AF.
- **AF Output Level:** the level of the sound to the computer.
- **AF SQL:** OFF (Open).
- **AF Beep/Speech... Output:** ON.

### Icom IC-705, IC-9700, IC-7760

**MENU > SET > Connectors > USB AF/IF Output**

- **Output Select:** AF.
- **AF Output Level:** the level of the sound to the computer.
- **AF SQL:** OFF (Open).
- **AF Beep/Speech... Output:** ON.

### Icom IC-7100

**MENU > SET > Connectors**

- **ACC/USB Output Select:** AF.
- **ACC/USB AF Level:** the level of the sound to the computer (50% from the factory).
- **USB Audio SQL:** OFF (OPEN).

The IC-7100 has no setting that sends its beeps or side tone to the computer.

### Icom IC-7410, IC-9100, IC-7600

- **USB Audio SQL:** OFF (OPEN), in the radio's Set mode. When ON, the sound stops whenever the squelch is closed.

Their manuals say the beep tones and voice announcements are not sent to the computer.

### Kenwood TS-590SG

- **Menu 72, Audio level of USB output for data communications:** the level of the sound to the computer (0 to 9, 4 from the factory).
- **Menu 75, Mixing beep tones for ACC2/USB audio output:** ON, to see your own sending. It adds the beeps, the side tone and the voice guide to the sound.

### Kenwood TS-590S

- **Menu 65, USB audio output level:** the level of the sound to the computer.
- **Menu 68, External AF output beep mix:** ON, to add the beeps to the sound.

### Kenwood TS-890S

- **Menu [7-08], USB: Audio Output Level:** the level of the sound to the computer (100 from the factory).
- **Menu [7-11], Audio Output Type (Rear Connectors):** All (the factory setting). All adds the beeps, the voice guidance and the side tone to the sound, so you can see your own sending.

### Yaesu FTdx10, FTdx101, FT-991A

- **CW OUT LEVEL:** the manual says it sets the level of the CW signal from the RTTY/DATA jack (50 from the factory). On the FT-991A it is menu 054.
- **CW OUT SELECT** (FTdx101 only): which receiver, MAIN or SUB, is sent out in CW (MAIN from the factory).

The Yaesu manuals have no setting that sends the side tone to the computer.

### Elecraft K4

- **MAIN RX > LINE OUT:** the level of the sound to the computer. The USB sound carries the same as the LINE OUT jack.
- **MENU: TX Monitor Level, Line Out:** =MON (the factory setting) sends your side tone to LINE OUT and to the USB sound, at the MON level, so you can see your own sending. OFF sends none.

### Elecraft K3S

- **CONFIG:LIN OUT:** the level of LINE OUT. The manual says settings above 10 are usually not needed. The USB port can carry the same line-level sound instead of the LINE OUT jack.

The K3S manual does not say whether the side tone is sent to the computer.

# Profile

A profile is your whole HolyLogger setup saved under a name: your station callsign and locator, the logins for LoTW, eQSL, QRZ and Club Log, the colours, the cluster, the radio, the CW macros, the SSB Msg buttons, the contest texts and every other choice in Options. Your logs and QSOs are not part of a profile.

Open **File > Profile Manager**. The list shows your profiles, and the one in use has **(Active)** beside its name.

## Saving a profile

1. Set HolyLogger up the way you want it.
2. Click **Save current settings as a NEW profile...** and give the profile a name.

To put later changes into a profile you already have, select it and click **Store current settings in this profile**. What the profile held before is replaced.

To change a profile's name, select it and click **Rename this profile...**.

## Activating a profile

Select a profile and click the green **Activate this profile** button. HolyLogger tells you that it will close and start again with that profile. Click **OK**, or **Cancel** to stay as you are. The log you are working in does not change, and your windows stay where they are.

If you have changes that will not be stored in a profile, the same message warns you that they will be lost. Click **Cancel** and store them first if you want to keep them.

While a profile is in use, HolyLogger starts with what the profile holds. Your changes are stored in the active profile when you close HolyLogger, and when you change to another profile.

If you want HolyLogger to ask you first, clear **Auto-save settings to active profile** in **Tools > Options > General**. When you close, click **Save** to store the changes, or **Don't save** to forget them.

If the file of the active profile is missing when HolyLogger starts, HolyLogger tells you, and starts with the settings you had last time.

## Profiles on all your computers

When you are signed in to Google Drive Sync, your profiles go to your other computers by themselves. Each profile is a small file of its own in your Google Drive, apart from your log.

- A profile you save, change, rename or delete on one computer changes on the others too, within a few minutes.
- Each computer chooses for itself which profile is active.
- If the active profile was changed on another computer, the changes come in by themselves. You see them the next time HolyLogger starts.
- If the same profile was changed on two computers, HolyLogger asks which one to keep.

The profile brings your settings, logins, CW macros, Msg recordings, eQSL accounts, column widths and CW speed. The COM ports, sound cards, folders and window places stay as they are on each computer.

All your computers need a HolyLogger version that has this.

**Going out to the field?** Make a second profile for it. Then what you change in the field does not touch your home profile.

## Moving your setup to another computer with a file

You do not need this if you use Google Drive Sync.

1. On your main computer, open **File > Profile Manager**, select the profile and click **Export this profile to a file...**.
2. HolyLogger asks who the file is for. Click **My other computer**, and save the file where the other computer can reach it, for example on a USB stick.
3. Install HolyLogger on the other computer.
4. Open **File > Profile Manager**, click **Import a profile from a file...** and choose the file.
5. HolyLogger tells you that it will close and start again with the profile. Click **OK**.

The other computer now has everything you are used to: all the settings, the eQSL accounts, Contest Radio Setup, the window places, the column widths and the CW speed. A window that does not fit the other computer's screens opens where it would on a new install.

The file holds your passwords. Keep it safe, and do not give it to anyone.

These do not move with the profile:

- **Your log.** To have the same log on both computers, use Google Drive Sync.
- **Google Drive Sync.** Sign in again on the other computer.
- **Your LoTW certificate.** It is kept by TQSL, not by HolyLogger. Use TQSL's own backup to move it.
- **Your radio's setup in OmniRig.** OmniRig keeps the radio model and the COM port, not HolyLogger. On the other computer, install OmniRig (**Links > Omni-Rig web page**), then open it with **Tools > Open OmniRig** and choose your radio and its COM port.

## Giving your setup to a friend

Select the profile, click **Export this profile to a file...** and choose **A friend**. You can send this file by email. Your friend loads it with **Import a profile from a file...**.

Your friend gets your colours, macros, windows, columns, cluster settings and the rest. These are left out:

- your callsign, name and locator
- all your logins and passwords
- your COM ports, sound cards and folders
- your Msg recordings
- the programs of the {RUN} macro

Your friend keeps his own. If you typed your name or callsign inside a macro, your friend will see it there.

## Working with no profile

Click **Stop using the active profile**. All your settings stay as they are, and the profile stays in the list for later. HolyLogger then simply remembers your changes as you make them, and the title bar shows **Profile:** ----.

## Deleting a profile

Select the profile and click the red **Delete this profile** button. Only the profile is deleted, never your logs. With Google Drive Sync on, it is also deleted on your other computers.

Everything the profile brought stays as it is: all the settings, the eQSL accounts, Contest Radio Setup and the rest. From then on HolyLogger simply remembers your changes as you make them, with no profile to save them into and no question when you close.

# Importing an ADIF file

An ADIF file holds QSOs from another program, from another computer or from a log you exported. HolyLogger can take all of them in at once.

## How to import

1. Open **File > Import ADIF** and choose the file. You can also drag the file onto the log table, or press **Import ADIF** in the Log Manager.
2. Choose where the QSOs go. **New log** makes a new log just for this file. **Current log** adds them to the log that is open now.
3. If the current log already has QSOs, choose **Merge** or **Replace**. **Merge** adds the QSOs of the file to it. **Replace** first saves a backup of the log, and then puts the QSOs of the file in place of the old ones.
4. When it is finished, a report tells you what went in.

- **Import Duplicates:** when it is off, a contact that is in the file more than once is stored only once. Contacts made under different callsigns of your own, or in different submodes such as PSK31 and PSK63, are all stored.
- HolyLogger keeps what the file says about uploads to LoTW, eQSL, QRZ.com and Club Log. When the file does not say if a QSO was sent, the QSO is **Not sent** and nothing is uploaded by itself. To upload these QSOs later, right-click the upload queue of the service in the **Tools** menu, choose **View Queue** and press **Re-queue All**.
- You can import one file at a time. Wait until it has finished before you start the next one.
- WWFF and POTA parks from other programs go into the park fields of the QSO.

# Exporting an ADIF file

Open **File > Export ADIF (Active Log)** to save the log in a file that other programs and web sites can read.

**File > Export Cabrillo (Active Log)** makes the file that you send to a contest. The button **Export Cabrillo** in the Log Manager does the same for the log you select there. Both are gray when the log is not a contest log.

To save all your logs at once, open **File > Log Manager** and press **Extract Database to ADIF**. Choose the open database or a backup, choose a folder, and press **Extract**. For backups kept in another place, like Dropbox, choose the place under **Backups from**, or press **Other Folder**. Every log that has QSOs is saved as its own ADIF file, in a new folder. The database and the backup are not changed.

- Your park, and the park of the other station, are also written where WWFF and POTA look for them.
- A contact with both a WWFF and a POTA park has the WWFF park there. The POTA site may then ask you for the park.
- The contest serial number is also written as a number.
- The message after the export shows the ADIF version of the file.
- When the log has mode names that are not official in the ADIF rules, HolyLogger tells you before the export. **Open Log Fixer** lets you put them right in the log, and **Export anyway** writes the file as the log is.

# UDP Ports Manager

HolyLogger can receive QSOs from other programs, and send yours to them. Open **Tools > Options > General > UDP Ports Manager**.

In the **Send** part, the address says who gets the message:

- **127.0.0.1** is one program on this PC.
- **The address of another PC**, for example 192.168.1.20, is one program on that PC.
- **255.255.255.255** is broadcast. It goes to every PC on your home network.
- **An address that starts with 224 to 239** is multicast. It goes only to programs that use the same group address.

The port chooses the program on that PC. The example lines send nothing until you tick them.

# Backups and Restore

A backup holds **all** your logs. HolyLogger makes one by itself once a day, when it starts, and keeps the newest 12. Everything is in **File > Backups & Restore**.

## Backup Now

Click **Backup Now** to make a backup at any time. The newest 4 of these are kept.

## Extra copies in another folder

If this computer breaks, its backups are lost with it. So keep a copy in another place, for example a cloud folder (Dropbox, OneDrive or Google Drive) or an external drive.

1. Tick **Keep an extra copy of my backups in another folder**.
2. Choose the folder.
3. If you want one more copy, tick **Keep one more copy in a second folder** and choose another folder.

From now on, each backup is copied there. **Each QSO is saved there too, as you log it**, so you do not lose the QSOs of today.

- If the folder is not there, for example when the drive is not connected, HolyLogger tries again until it is.
- Each computer has its own folder inside the folder you chose. Two computers can use the same cloud folder.

## Bringing back a backup

1. Open **File > Backups & Restore** and click a backup in the list. On the right you see what is in it.
2. Click **Restore This Backup...** and confirm.
3. If you logged QSOs after that backup, HolyLogger asks if you want them added. Click **Yes** to have them back too.
4. HolyLogger restarts with the logs of the backup.

The logs you had before are not deleted. They are kept as one more backup in the list.

If you changed or deleted a QSO after the backup, that change is not in it.

## When your log is empty

If your log is empty when HolyLogger starts, and there is a backup with QSOs, HolyLogger asks if you want to bring it back. Click **Yes** to have your QSOs back. If you deleted your logs yourself, click **No** and they stay deleted. The backup is kept, and you can still bring it back from **File > Backups & Restore**.

The last backup that has QSOs is never deleted.

## On a new computer

The list is empty there. Click **Other Folder...** and choose the folder where you keep your extra copies. Their backups show in the list, with the name of the computer that made them. Click **This Computer** to go back.

## A log you deleted

When you delete a log in the Log Manager, its QSOs are first saved as an ADIF file in the folder under **Deleted logs**. To bring the log back, use **Import ADIF**.

# Record QSO and PLAY

In SSB, two buttons sit in one frame above the four Msg buttons. **Record QSO** records what you hear from the radio. **PLAY** sends a recording on the air, or plays it to you on the computer's speakers.

![Record QSO and PLAY, at the top of the main window, above the four Msg buttons](qso-record-play.png)

## When the buttons work

- Both buttons show in SSB. A button is gray when HolyLogger cannot find the sound device it needs. Point at it to see what is missing, and click on it to open the setting it needs, marked with a red frame.
- **Record QSO** works when HolyLogger knows where the radio's sound comes in. Open **Options > General**, and in the **Input Device** box choose the radio's device under **Listen to:**. The device must also be plugged in. With **System default** the button stays gray, because that is usually the computer's own microphone.
- **PLAY** works when the sound card that goes to the radio is chosen in **Tools > Audio Messages** and is plugged in.
- The buttons turn gray and back by themselves when you pull the cable out or plug it in.

An older radio with no USB works too. Bring its sound to the computer through an interface box (such as a SignaLink) or a cable into the computer's line-in, and choose that device under **Listen to:**.

## Recording a QSO

1. Press **Record QSO**. While it records, the button shows **Record ■**.
2. Press **Record ■** to stop. A small window opens with three choices.

- **Save As: LAST** keeps it as LAST. The next LAST replaces it.
- **Save As...** lets you choose a name and a folder. The name starts as the callsign and the UTC date and time.
- **Cancel** throws the recording away.

Recordings are saved as WAV or MP3 files. Choose which in **Options > General**, under **Recordings**. MP3 files are much smaller. In **Save As...** you can still pick the other kind for one recording. The recordings you make in **Tools > Audio Messages** follow the same choice.

A recording stops by itself after 60 minutes.

Recordings are kept in their own folder, **QSO Recordings**, beside your log, next to **Exported Logs**. LAST is always there. **Save As...** can put a recording anywhere you like, and opens there the next time.

## Playing a recording

Press **PLAY**. A small window opens:

- **Transmit LAST** and **Transmit file...** send the recording on the air. With **Transmit file...** you first hear the recordings on your speakers, and nothing goes on the air until you click **Transmit**. They use the same sound card, level and transmit switching as the Msg buttons, all set in **Tools > Audio Messages**.
- **Listen to LAST** and **Listen to file...** play it only on your speakers, the ones chosen in **Tools > Audio Messages**. The radio stays on receive.
- **Cancel** closes the window.

While it plays, the button shows **PLAY ■**. Press it again, or press **Esc**, to stop. Esc stops it even while you are typing a frequency.

Both MP3 and WAV files can be played, whatever is chosen under **Recordings** in **Options > General**.

## The level on the air

The level of the sound you transmit is set by **Level to the radio** in **Tools > Audio Messages**, the same level the Msg buttons use. Watch the radio's ALC meter while you transmit: raise the level until the ALC just moves, and keep it inside its zone. Too much drive makes your signal wide and distorted.

# Repeating a message

HolyLogger can send the same message again and again, for example your CQ.

## Starting it

- With the mouse: hold one of the four Msg buttons for 1 second.
- On the keyboard, in SSB: hold **F5**.
- On the keyboard, in CW: hold the key of a macro that calls CQ.

The button goes in, and pops up when the repeat starts. Then you can let go.

A CW macro that also does something else, like logging the QSO, is sent only once. RTTY messages do not repeat.

## The countdown

After each message, big green numbers below the buttons count down to the next transmit.

## Stopping it

- Press PTT, **Esc**, or the same button again.
- Press **Space** while the numbers count down.
- Change the mode, or turn the dial more than 500 Hz.
- Type in the CW Keyer window.

Typing a callsign in the main window does not stop it. Press **Esc** or **Space** first.

## The wait between messages

Open the Macros Editor and set the seconds, 1 to 60. It is used in CW and in SSB.

# Cluster alerts

The Cluster can tell you when a spot you are waiting for comes in. It does this with a sound and with a colour in the list of spots.

## Callsign colours

The colour of the callsign tells you if you worked it before.

- **Red callsign:** a new entity. You have never worked it.
- **Orange callsign:** you worked this entity, but it is not confirmed on LoTW.
- **Dark green callsign:** you worked this entity before, but not this station.
- **Blue callsign:** you worked this station before, on this band and in this mode.
- **Blue callsign with a small red star:** you worked this station before, but not on this band or not in this mode.

Red and orange are alerts. Dark green and blue are only information, and do not ring by themselves.

![One spot of each callsign colour, in the same order, with invented callsigns](alert-callsigns.png)

## Frame colours

A frame tells you that you wait for this spot, or that it is a DXpedition.

- **Purple frame round the row:** the spot is on your Alerts list.
- **Green frame round the callsign:** the spot is needed for a certificate you asked to be told about.
- **Yellow frame round the callsign:** a DXpedition. If you ticked **Alert on DXpedition spot**, it also rings and goes to the top.

![One spot of each frame, in the same order, with invented callsigns](alert-frames.png)

## Colours in the CW and RTTY decoders

The CW and RTTY decoders use the same colours, frames and star, for every callsign that QRZ.com knows. Point at the callsign: the window that opens gives the reason. It also gives the azimuth from your locator to the station; "About" means QRZ.com has no grid for it, so it is to the middle of its entity. The decoders make no sound for an alert. A white callsign on blue only looks like a callsign: QRZ.com has not confirmed it.

## The QRZ card

Rest the mouse on a callsign in the Cluster. A small card shows the station's flag, name, zones, grid and azimuth. A LoTW user's card is yellow. Click the callsign to open its page on QRZ.com. To stop the card, click the gear in the Cluster window and untick **Show the QRZ card when the mouse is on a callsign**.

## Why is this spot an alert?

Point at the entity name of the spot. A small box gives the reason, for example "State Alert: Texas is on your Alerts list." If there is more than one reason, you see them all. This works for the purple and the green frames.

For a green frame it says what is not confirmed yet, for example "Lithuania is not confirmed in CW, needed for DXCC CW." You may have worked the station before: a certificate counts only confirmed contacts.

## The Alerts list

Click the red bell in the Cluster window. The number on the bell is how many alerts you have. The **?** in the Alerts window shows how an alerted spot looks. The **?** inside that window explains how to use the Alerts window.

Click **Only**, under the bell, to see only the spots on your Alerts list. The button is blue while it is on. Click it again to see all the spots.

Right-click the bell to turn all the alerts off for a while. The bell becomes gray, and there are no alert frames and no alert sounds. Your list is kept. Right-click the bell again to turn the alerts on.

![The Alerts window](cluster-alerts.png)

- **A callsign:** type it on the empty line at the bottom of the table. 4Z5SL also finds 4Z5SL/M and 4Z5SL/P. You can also right-click a spot and choose **Copy to Alert**.
- **Many callsigns at once:** a star (*) stands for any letters and digits. \*WWA finds every callsign that ends with WWA, such as EG3WWA. 4X\* finds every callsign that begins with 4X.
- **An entity:** in **Alert on Entity**, type the entity number or its name, and press Enter or click it in the list. 336 finds Israel.
- **A USA state:** in **Alert on USA State**, type the two letters or the name, and press Enter or click it in the list. TX finds Texas.
- **A CQ zone or an ITU zone:** in **Alert on CQ Zone** or **ITU Zone**, type the zone number and press Enter. The zone comes from HolyCluster when it sends one with the spot. If it does not, the spot counts only when its callsign tells the zone for sure. So a call with a stroke does not count, and neither does a call from a big country with many zones, like the USA or Russia.
- **DXpeditions:** tick **Alert on DXpedition spot**. The sample beside it shows the yellow frame. A DXpedition gets a purple frame only if it is on your list for another reason too.
- **Modes and bands:** tick a mode or a band, and every spot in it is an alert.

Each line has the frame that its spots have in the Cluster: purple for your own lines, and green for a certificate. A mode or a band you ticked has a purple frame too.

Each callsign, entity, state and zone has its own **Mode**. Leave it on **Any**, or choose one mode to be told about that mode only.

To take a line off the list, click it so that it turns blue, and press **Remove**.

To sort the list, click **Callsign**, **Entity** or **Mode** at the top. The first click sorts A to Z, the second Z to A, the third puts the list back. The arrow next to the title shows the order. The certificate lines always stay on top.

A spot on the Alerts list goes to the top of the spots. If it is on a band or a mode you are not showing, it is pinned above the table. In Live Scale the spots stay in the order of their frequency.

## USA states

The Cluster shows the state of a USA station after its callsign, for example K5AAA (TX). A spot does not say which state the station is in. HolyLogger takes it from the station's QRZ page, so the state can appear a moment after the spot.

- You need a QRZ subscription, and your QRZ login in HolyLogger. Alaska and Hawaii work without it.
- The alert can come a moment after the spot, when QRZ answers.
- A callsign with a / such as K5AAA/P shows no state and gives no state alert, because the station may be away from home.
- A station in Washington DC shows as (DC), and counts as Maryland for the alert.

## Certificates

In Log Statistics, open a certificate and click **Alert me in the cluster**. From then on, a spot you still need for that certificate gets a green frame. The certificate also shows in green on the Alerts list. Remove it there to stop its alerts.

## The sounds

Click the gear in the Cluster window. Under **Sound alerts** you can turn each sound on or off, choose it and test it:

- **New-entity spot:** for the red callsigns, and for the green frames.
- **Alerts list spot:** for the purple frames, and for DXpeditions if you ticked **Alert on DXpedition spot**.
- **Unconfirmed spot:** for the orange callsigns.

**Browse...** opens the sound browser. The first lines are spoken alerts, then the Windows sounds. You can also choose a WAV or MP3 file of your own. A long file is cut after 15 seconds.

The sounds play only while the Cluster window is open. The Alerts list rings for every band and mode. The other sounds ring only for the bands and modes you show in the Cluster.

If several alerts come together, you hear one sound. The Alerts list comes first.

# A sound when a QSO is saved

HolyLogger can play a sound each time a new QSO goes into the log. It plays also for a QSO that comes from another program, such as WSJT-X.

1. Open **Options > General**.
2. Under **Audio Alerts**, tick **Play a sound when a QSO is saved**.
3. Click **Browse...** and choose a WAV or MP3 file in the sound browser. **Chime** goes back to the Windows chime.
4. Move **Volume**, and click **Test** to hear it. A weak file is made louder by itself, so start with a low volume.

The sound plays on the device under **Select audio device**. Choose your speakers there, not the radio.

# The sound browser

Every **Browse...** button for a sound opens the same window. It shows all the WAV and MP3 files of a folder, and you hear them one after the other.

1. Press the **↓** and **↑** keys, or click **Next** and **Previous**. Each sound plays when you come to it.
2. Press **Space** to stop the sound, or to hear it again.
3. To see another folder, choose it in **Folder**, or click **Other Folder...**.
4. If you do not know where your sounds are, click **Find My Sounds**. The MP3 files are first in the list, then the WAV files. You can listen while it still searches.
5. Under **Show**, tick **MP3 files**, **WAV files** or both.
6. When you like a sound, click **OK**. **Cancel** changes nothing.

**Find My Sounds** finds the MP3 files on all the disks of your computer. It finds WAV files only in Music, Documents, Desktop and Downloads. It does not look in Windows, in installed programs or in hidden folders.

The words **in use now** show the sound you have today.

You find it in the sound of a saved QSO, the sound alerts of the Cluster, the four messages of **Tools > Audio Messages**, and **Listen to file...** and **Transmit file...** of the **PLAY** button. There, the newest recording is first.

# Antenna Rotator

HolyLogger can show where your antenna looks, and turn it to the station you work. You set it up once in **Tools > Options > Antenna Rotator**, and use it on the Polar map.

## Setting it up

1. Turn on the control box of your rotator, and connect it to the computer.
2. Open **Tools > Options > Antenna Rotator** and tick **I have an antenna rotator**.
3. Choose your rotator from the list.
4. If it is connected by a cable, choose its **Port** and its **Speed**. If it is reached over the network, type its address.
5. Click **Test the connection**. The test can take up to 25 seconds.

A green box means it works, and tells you where your antenna looks now. A red box tells you what is most likely wrong.

**Read the antenna direction every** is how often HolyLogger asks the rotator, from 1 to 5 seconds. 1 is good for most rotators.

No antenna to try it with? Choose **Virtual rotator** at the top of the list. It is not a real antenna, but you can see how everything works.

## Another program already controls my rotator

Two programs cannot share one rotator cable. If another program on this computer already shares your rotator through Hamlib (rotctld), and the rotator you set here does not work, HolyLogger uses that program by itself and tells you so in a blue box. You have nothing more to do.

To control the rotator from HolyLogger instead, close the other program and take off the tick **Another program already controls my rotator**.

## Limited azimuth

Most rotators cannot turn round and round, because the cables would break. **Limited azimuth** is the direction your antenna must never pass, from either side. A short red bar marks it on the Polar map.

- If north is the middle of your rotator's turn, write **180**.
- If south is the middle, write **0**.

Sometimes the short way crosses this direction. Then HolyLogger turns the antenna the long way round.

## On the Polar map

- **The yellow line** and the yellow number at the top right show where your antenna looks now.
- **The yellow circle** is where you want the antenna.
- **The pink line** shows the direction of the station you typed. The pink arc shows how far the antenna still has to turn.

If you do not see them, click the map button at the top right of the map until you see the round map.

## Turning the antenna

There are three ways:

- **Drag the yellow circle** and let it go. The antenna turns there. While you drag, the direction shows in numbers beside the circle.
- **Click a direction.** Type a callsign, and two buttons show at the top left of the map. The yellow one is the short path, and the black one is the long path.
- **Auto turn.** Tick it in **Tools > Options > Antenna Rotator**, and the antenna turns to the station by itself when you type its callsign. It does not turn for a small difference. You choose how small.

While the antenna turns, a red **STOP** button is on the map. Click it to stop the antenna at once.

If the antenna does not move, or turns the wrong way, HolyLogger stops it and tells you on the map what is most likely wrong.

# Connecting your radio

HolyLogger can talk to your radio in two ways. Choose one in **Tools > Options > General**, beside **Enable CAT with**.

- **Omni-Rig** is a separate program that you install yourself.
- **Hamlib** comes with HolyLogger, so there is nothing to install.

Both give you the same things: frequency, mode, split, CW, voice messages, the S meter, contest radio commands and Radio Setup. What works depends on your radio.

The bold line beside the radios tells you if the radio is connected. **Green** means it is. **Red** means it is not. Gray means that HolyLogger is still trying. With Hamlib this can take up to 30 seconds, and a small circle turns beside **Connecting to Hamlib...**. If the radio does not answer by then, the line tells you what is wrong.

## With Hamlib

1. Click **Hamlib**. If OmniRig is running, HolyLogger asks you if it may close it, because Hamlib needs the radio for itself. Click **Close OmniRig** to go on, or **Cancel** to stay with Omni-Rig.
2. Choose your radio in the list. Open the list and type a part of the name, for example 7300, and only the matching radios stay. You can keep three radios, and change between them with **1**, **2** and **3**.
3. Switch the radio on, and connect its USB cable.
4. Click **Find my radio**. HolyLogger finds the COM port and the speed, and connects.

To set the radio yourself, click **Open Hamlib**. It is also in the **Tools** menu.

- **Usual values** puts back the settings that suit your radio.
- **Test** asks the radio once, and tells you if it answers.

## With Omni-Rig

1. Click **Omni-Rig**.
2. Click **Open OmniRig**, and choose your radio, its COM port and its speed.
3. Back in HolyLogger, choose the same rig number, **1** or **2**.

**Find my radio** is here too, but only for these radios: FT-710, FT-891, FT-991, FT-991A, FTDX10, FTDX101, IC-7300, IC-7300MK2, IC-7610, ID-5100, TS-590S and TS-590SG.

## Using the radio in other programs too

With Hamlib, other programs can use the radio while HolyLogger runs. In the other program choose the radio **Hamlib NET rigctl**, with the address 127.0.0.1 and port 4532. Do not give it the COM port: only one program can hold that.

## When another program holds the radio

Some programs hold the radio themselves and share it as Hamlib NET rigctl, for example TRXdeck. HolyLogger can take the radio from them, and you need no virtual COM port.

1. In the other program, switch on its Hamlib sharing (NET rigctl or rigctld). Its port is usually 4532.
2. In HolyLogger choose **Hamlib**, and in the list of radios choose **Hamlib NET rigctl**. It is under H, or type rigctl in the search box.
3. If the port is not 4532, or the program runs on another computer, click **Open Hamlib** and type the address and the port. Click **Test** to check them.

HolyLogger gets the frequency and the mode, and can set them. Split and transmit work if the other program allows them. The S meter, CW from the radio, contest radio commands and Radio Setup do not work this way, because HolyLogger does not know which radio is there.

# Radio Setup

**Tools > Radio Setup** shows your radio's settings on one page, and it can find your radio's COM port and speed. The settings are sent over CAT.

It works with these radios: FT-710, FT-891, FT-991, FT-991A, FTDX10, FTDX101, IC-7300, IC-7300MK2, IC-7610, ID-5100, TS-590S and TS-590SG. The window opens for the radio you chose in **Tools > Options > General**.

## Find my radio

Use it when HolyLogger does not reach your radio, or when you do not know its COM port or its speed (baud rate).

1. Choose your radio's model. With Omni-Rig you do it in **Tools > Open OmniRig**, and with Hamlib in **Tools > Options > General**.
2. Switch the radio on, and connect its USB cable. The ID-5100 needs a CI-V cable.
3. Open **Tools > Radio Setup** and click **Find my radio**.

With Hamlib, everything here is the same, only the buttons and messages say Hamlib in place of OmniRig.

If the radio is connected already, its COM port and speed show at once, and OmniRig is not touched.

If it is not connected, HolyLogger tries every COM port at every speed until the radio answers. OmniRig must be closed meanwhile, and HolyLogger starts it again by itself. If another program uses OmniRig, HolyLogger asks you first.

Nothing is changed before you choose, and **Cancel** leaves everything as it was. When the radio is found:

- **Keep** puts this COM port and speed into OmniRig. This is the right choice for most people.
- **Change speed** is for another speed. It works in one way for a Yaesu and in another way for an Icom.

A **green** dot means the radio is connected. A **red** dot means it is not.

### Changing the speed of a Yaesu

Click **Change speed**, choose the speed, and click **Set radio and OmniRig**. HolyLogger sets the speed in the radio, and puts it into OmniRig after the radio has answered at it.

### Changing the speed of an Icom

The computer cannot change the speed of an Icom. You change it on the radio itself:

1. On the radio press **MENU**, then touch **SET**, **Connectors**, **CI-V**.
2. **CI-V USB Port** must be **Unlink from [REMOTE]**.
3. Set **CI-V USB Baud Rate** to **Auto**, or to the speed you want.
4. Click **Look again** in HolyLogger.

On the ID-5100: press **MENU**, touch **Function**, **CI-V**, and set **CI-V Baud Rate** to **Auto**.

When the radio is on **Auto**, HolyLogger may show a list of speeds after the search. Choose one and click **Set this speed**.

### Changing the speed of a Kenwood TS-590

You change it on the radio itself. On the radio press **MENU**. For the USB cable go to menu **62** on the TS-590S, or **68** on the TS-590SG. For the COM connector it is **61**, or **67**. Set the speed, then click **Look again** in HolyLogger.

### The radio is not found

- Is the radio switched on, and is its USB cable connected?
- Is another program using the radio's COM port? Close that program, then click **Try again**.
- Does the computer have the USB driver for the radio? You get it from the web site of the radio's maker.
- Is the right radio model chosen, in OmniRig or in Hamlib?

## The radio's settings

The settings are in boxes: Transmit, Filters, Radio, Receive and CW. What you change here changes in the radio at once. A knob you turn on the radio moves here too.

- Roll the mouse wheel over a slider to move it one step.
- A blue switch is on.
- **Noise blanker** and **Noise reduction** are switches above their sliders. Click the name to switch it on or off.
- A slider with a blue handle works now. A slider with a gray handle does nothing now, for example because its switch is off.
- A setting is gray when it does not work in the mode the radio is in now.

At the top right you see the mode, the frequency and the signal the radio hears. While you transmit, the bar shows the SWR. On the ID-5100 and the TS-590 it shows the power.

A button with a red frame **transmits**. **Stop transmitting** puts the radio back to receive.

## Setup Profiles

A Setup Profile keeps the radio's settings under a name, for example one for SSB and one for CW. Each radio model has its own Setup Profiles.

- **Save as...** makes a new Setup Profile from the radio as it is now.
- **Send to radio** sets the radio as in the chosen Setup Profile.
- **Save** writes the radio's settings now into the chosen Setup Profile.
- **Delete** deletes the chosen Setup Profile.

When the window opens, the last Setup Profile you sent or saved is chosen. It is not sent to the radio until you click **Send to radio**.

## Voice messages in the radio

These are the messages kept in the radio itself, not the recordings of HolyLogger.

1. Click the number of the message.
2. Click **Play** to send it once, or **Repeat** to send it again and again. **Seconds between repeats** is the wait between them.
3. While the message plays, the button you clicked says **Stop**. Click it again to stop. **Stop transmitting** at the top does the same.

Voice messages play only in SSB, AM or FM. In another mode a red line tells you so. Click **Change to SSB** beside it, and the radio goes to LSB or USB.

With a Yaesu radio, **Record** records a new message with the radio's microphone. With an Icom radio, record the messages on the radio itself.

# S Meter

The bar under the two **RST** boxes is the S meter of your radio. It shows how strong the signal is that you hear now.

- **Green** is S1 to S9.
- **Red** is over S9.
- The value is written beside the bar: **S7**, or **+20** when the signal is 20 dB over S9.

**Double-click the bar** to write the strongest signal of this contact in **RST S**. On SSB that is **57** or **59+15**. On CW it is **579** or **599**, never with a plus.

The strongest signal is measured again each time you type or change the DX callsign, clear the form or save the QSO.

If a strong noise or another station made that value too high, **right-click the bar** and choose **Reset it**. The strongest signal is then measured again from now. A report that is already in **RST S** does not change; double-click the bar to write the new one.

The bar is empty while you transmit, and when the radio is off. It is not shown in a contest log.

## Radios with the S meter

The bar shows only when CAT is on, and only for a radio that can send its S meter to the computer:

- **Icom:** IC-703, IC-705, IC-706MKIIG, IC-718, IC-746, IC-746PRO, IC-756PRO, IC-756PROII, IC-756PROIII, IC-910, IC-7000, IC-7100, IC-7200, IC-7300, IC-7300MK2, IC-7410, IC-7600, IC-7610, IC-7700, IC-7760, IC-7800, IC-7850, IC-7851, IC-9100, IC-9700, IC-R75, IC-R8500, IC-R9500
- **Yaesu:** FT-450, FT-710, FT-817, FT-818, FT-857, FT-891, FT-897, FT-950, FT-991, FT-991A, FT-2000, FTDX10, FTDX101, FTDX1200, FTDX3000, FTDX5000, FTDX9000
- **Kenwood:** TS-480, TS-570, TS-590, TS-690, TS-850, TS-870, TS-890, TS-990, TS-2000
- **Elecraft:** K2, K3, K4, KX2, KX3
- **Xiegu:** G90, X-6200

With any other radio there is no bar. If your radio is on the list and does not answer, the bar goes away, and comes back when the radio answers.

The bar may be a little different from the meter on the radio, because not every maker says exactly where S9 is.

# Satellite Mode

Satellite Mode is for QSOs through a satellite. While it is on, HolyLogger shows both the frequency you send and the frequency you receive, and marks every QSO you save as a satellite QSO.

## Setting it up

1. Open **Tools > Options > Satellite Mode** and tick **Satellite Mode**.
2. Type the **Satellite Name**. It is saved with every QSO.
3. Type the **Satellite Tx Shift (MHz)**. HolyLogger adds it to the frequency it reads from your radio, to get the final frequency you send. For example, if your radio is on 432 MHz and you send on 2400 MHz, write **1968**. If your radio already shows the frequency you send, write **0**.
4. Type the **Satellite Rx Shift (MHz)**. This is how far the frequency you receive is above the final frequency you send. For the QO-100 satellite, write **8089.5**.

## On the main window

- **The arrow up** marks the frequency you send. This is the frequency saved in your log.
- **The green arrow down** marks the frequency you receive. It takes the place of the band.
- **The dish** beside the clock shows that Satellite Mode is on. Click it to open the satellite settings.

A red **!** in place of the green arrow means that the frequency you send is not in any ham band. If you are not working through the satellite, turn Satellite Mode off.

## Changing the frequency

You can change either frequency, and the other one changes with it.

- **With the mouse wheel.** Roll it over the number. A yellow band shows which digits will change. When HolyLogger is connected to your radio, this tunes the radio.
- **By typing.** This works when Freq & Mode is on Manual, or when no radio is connected. The numbers are then on a pink background, with a red frame. Click the number, type the new frequency and press **Enter**. Press **Esc** to go back to the frequency that was there.

## When you finish

Take off the tick **Satellite Mode**. If you leave it on, your next QSOs are saved as satellite QSOs too, and the Tx shift is still added to the frequency of your radio.

When you open a contest that is not worked through satellites, HolyLogger turns Satellite Mode off by itself.

# Callsign information from HamQTH

QRZ.com gives a locator only to paying members. HamQTH.com is a free site that also knows many callsigns.

HolyLogger always asks QRZ first. When QRZ gives no name or no locator, or when you have no QRZ login, HolyLogger asks HamQTH. It fills in only the boxes that are still empty. A locator that is not in the country of the callsign is not used.

A CQ or ITU zone that the country does not have is not used either, from QRZ or from HamQTH. Some stations have a wrong zone on their page. The right zone stays in the box, and a yellow message under the zones tells you about it. It goes away after a few seconds, or when you click it.

1. Open **Tools > Options > HamQTH Service**.
2. Press **Open a free account**, and register on HamQTH.com.
3. Type your HamQTH user name and password, and press **Test Connection**.

**Get callsign information from HamQTH** is ticked from the start. Clear it if you do not want HolyLogger to ask HamQTH.

# Filling empty names and locators in the whole log

**Tools > Full-Log QRZ Service** looks up your whole log on QRZ.com. It writes the name and the DX locator into the QSOs that have none.

- It fills only what is empty. A name or a locator that is already in your log is never changed.
- Each callsign is looked up once, and all its QSOs are filled. A big log takes a few minutes. You can press **Stop** and go on later.
- What QRZ.com does not have stays empty. QRZ.com gives a locator only to paying members. The **Full internet check** in the Log Fixer also asks HamQTH.com.
- For a station that worked from another country, like EA6/DK5ON, the locator of its home is not used.
- When it stops before the end, it tells you why: you are not logged in, QRZ.com refuses more questions, or QRZ.com does not answer.

When QRZ.com refuses your user name or password, HolyLogger does not send them again and again. Correct them in **Tools > Options > QRZ Services**, or press **Test Connection** there.

# LoTW and a callsign with a /

LoTW needs its own certificate for every callsign you used on the air. 4Z5SL/1 is not 4Z5SL for LoTW, because the other station logged 4Z5SL/1. Without that certificate, HolyLogger leaves those QSOs in the LoTW queue and the upload report says "no TQSL certificate".

To fix it, open TQSL, choose **Callsign Certificate**, then **Request New Callsign Certificate**. Type the callsign with the /, and the date of its first QSO. Leave the last date empty. When the certificate comes by e-mail, open it to load it into TQSL, and make a Station Location for that callsign. The next upload sends those QSOs.

The confirmations still count for your DXCC, when you worked from the same entity. If LoTW puts them in a separate DXCC account, merge it into your main one on the LoTW website.

# Paper QSL cards

HolyLogger keeps two ticks for paper cards: one for a card you received, and one for a card you sent.

1. Right-click the QSO in the log, and click **Edit**.
2. For a card you received, tick **Paper QSL**. For a card you sent, tick **Paper QSL sent**.
3. Click **Save**.

- The log and the Log Workshop show the cards you received in the column **Paper**, and the cards you sent in the column **Paper Sent**, at the far right.
- In **Tools > Log Workshop**, choose **Paper sent** to find the QSOs you sent a card for, or did not.
- **Paper**, in the row **Confirmed on**, does the same for the cards you received.

# Screen size

To have the main window, Radio Control, the Cluster and the CW Decoder all open side by side, you need a screen of at least **1920 x 1080**, with the Windows display scale at **100%**.

# Date, Time and Frequency: Auto or Manual

HolyLogger can fill in the date, the time, the frequency and the mode for you, or you can type them yourself. The colour of each box tells you which:

- **Light blue:** HolyLogger fills it in. You cannot change it.
- **Light red:** you fill it in.
- **Yellow:** you are changing a QSO that is already in the log.

## Date and Time

Under the words **Date** and **Time** there is a small picture:

- **A lock on light blue (Auto):** the date and time follow the UTC clock, every second. This is the normal way to log a QSO you are making now.
- **A pencil on light red (Manual):** the date and time stay as you set them. Use this to log a QSO you made earlier, for example from a paper log.

![The two pictures under Date and Time: the lock in Auto, the pencil in Manual](time-lock-pencil.png)

Click the lock or the pencil to switch between Auto and Manual.

When you switch back to Auto, the date and time jump to the UTC time now.

## Frequency and Mode

Next to **Freq** in the bar at the bottom of the window you choose where the frequency comes from:

- **CAT:** HolyLogger reads the frequency and the mode from your radio. The frequency shows in the black display at the top. While the radio sets the mode, the **Mode** box is light blue.
- **Manual:** you type the frequency in the light red box at the top, and you choose the mode in the light red **Mode** box. **Manual** is light red in the bottom bar too.

HolyLogger always starts in **CAT**. When no radio answers, you can still type the frequency and choose the mode, the same as in Manual.

While Manual is on, the Radio Control Panel says **Manual mode is on**, in red. Click **Follow the radio** there to go back to CAT.

When you switch the frequency from Manual back to CAT, the date and time go back to Auto as well.

## The limits of the bands

To see where each band starts and ends, open **Tools > Options > Radio Control Panel** and click **Band limits**. The limits are from the official ADIF list, and you cannot change them. They cover all countries, so your own country may allow less.

# Worked before: the matrix

When you type a callsign, the matrix shows on which bands you worked the station, in SSB, CW and DIGI. The dish is for satellite.

- **A green tick:** you worked the station on this band.
- **A green tick with yellow behind it:** you worked it, and the QSO is also confirmed by one of the services you ticked in the Options (see below).
- **A green tick on white, with a black frame:** you worked it, and you have a paper card. You see this only when **Paper card** is ticked in the Options.
- **Half yellow and half white, with a black frame:** you have both, a paper card and a confirmation from a ticked service.

The matrix is in two places: a line in the main window, and a window of its own, **View > Matrix**.

In **Tools > Options > User Interface**, under **Matrix**, you choose:

- **Show matrix in main window:** tick it to see the line in the main window.
- **Current mode only:** see only the mode you are using now.
- **These modes:** tick the modes you want to see: **SSB**, **CW** and **DIGI**. **All modes** ticks the three together. At least one stays ticked. This is for the line and for the window.
- **LoTW**, **eQSL**, **QRZ** and **Club Log**, under **Worked and confirmed:** tick who may confirm a QSO. One of the ticked services is enough to make the band yellow.
- **Paper card:** tick it to see the bands with a paper card too. It is not ticked at first. At least one of the five ticks always stays.

# The View menu

The **View** menu opens the other windows of HolyLogger.

- The first windows in the list are the **Map**, the **Cluster**, the **Radio Control Panel**, the **CW Keyer**, the **CW Decoder** and the **RTTY Decoder**.
- Below the line are the **Signboard**, the **Timer**, the **Matrix** and **Who Spotted Me**.
- **A green light at the end of a line means that this window is open now.** No light means that it is closed.
- Click **Map** to open the map, and click it again to close it.
- **Window Layout > Factory Layout** puts the Radio Control Panel, the log and the Cluster side by side. When the mode is CW, the CW Decoder is there too. The other windows close. A window that is in the middle of a job, such as an upload, stays open.
- **Window Layout > Save My Layout 1** remembers the windows that are open now, their places and their sizes. A window open to the full screen comes back that way.
- **Window Layout > My Layout 1** puts them back the same way. A window that was closed when you saved is closed again.
- **My Layout 2** and **Save My Layout 2** work the same. So you can have two layouts, for example one for FT8 and one for CW. The layout you saved before is My Layout 1.
- **A green light** shows which layout you chose last. HolyLogger starts with that layout. If you moved a window or opened another one, choose **Save My Layout 1** or **Save My Layout 2** to keep it.

# Choosing the log table's columns

You choose which columns the log table shows. A hidden column is only out of sight. Nothing is deleted from your log.

Click any column title to sort the log table by it. Click again to turn the order around. A triangle shows which column sorts. While another column sorts, a new QSO goes to its place in that order, and not to the top. Click **Date** to see the newest QSO on top again.

## Opening it

Right-click anywhere on the log table and pick **Choose Columns…**. It is also in the menu: **View > Log Table Columns…**.

![Choose Columns](choose-columns.png)

## Choosing

- Tick a column to show it. Untick it to hide it. The table changes at once.
- A new column joins at the right end of the table. Drag its name to move it.
- **Date**, **Time** and **Callsign** are always shown.
- The six **Received Confirmation** columns are shown or hidden together.
- **OK** keeps your choice. **Cancel** puts the table back as it was.
- **Standard** brings back the columns HolyLogger comes with.
- **LoTW Upload**, **QRZ Upload**, **eQSL Upload** and **Club Log Upload** show if a QSO was uploaded, is waiting or was not sent.
- **Fixed** shows what the Log Fixer did with a QSO.

## In a contest

A contest can have a log table of its own. When it does, **Choose Columns…** opens that contest's table, and your choice there is for that contest only.

## In the Log Workshop

The Log Workshop offers the same columns, and has its own choice of them. Right-click its table and pick **Choose Columns…**. A column you search by shows even when it is not ticked.

# Searching by country in the Log Workshop

1. Open **Tools > Log Workshop**.
2. Choose a country in the country list, and press **Search**.

The list shows every country of today once, with its official name and number, also when you never worked it. You can type the beginning of a name, or the number: 336 is Israel.

HolyLogger goes by the country number saved in each QSO. So it also finds QSOs where the name of the country is spelled another way.

**Deleted countries**, at the top of the list, finds the QSOs with countries that no longer count. You see it only when your log has such QSOs. In every log table they are white on black.

## Searching by state

The **State** list shows all the 50 states of the USA with their names, also when you never worked them. Choose **CT - Connecticut** and press **Search**, and you see your QSOs with stations in Connecticut.

After the 50 states come the states and provinces of other countries that your log has, each with its country, such as **ON (Canada)**. The same letters can be used by two countries: **MA - Massachusetts** finds only stations in the USA, and **MA (European Russia)** only stations in Russia.

## Searching for a text in any field

Use **Any text** when you remember a word but not where it is written. Type it, for example **Haifa**, and press **Search**. You see every QSO that has this text somewhere, such as in the callsign, the name, the QTH, the comment or the notes. Capital letters do not matter.

The table also shows the columns where the text was found. **Any text** does not look in the date and the time: they have boxes of their own. You can use it together with the other boxes, for example with a band.

# Log Fixer

The Log Fixer checks your QSOs for errors and offers corrections. Nothing is changed until you approve it.

1. Open **Tools > Log Workshop** and press **Log Fixer**.
2. Choose which QSOs to check: all, never checked, or QSOs you already fixed, approved or edited.

![The Log Fixer, with invented QSOs](log-fixer.png)

- **A: the kinds of problems it found**, with the number of QSOs and a short explanation. Click a kind to see only its QSOs. Tick the box beside it to choose all its QSOs. A yellow kind is not an error: the internet says something else, so please check it. A pink kind has no correction to offer, so you correct it by hand.
- **B: Full internet check** looks up every callsign on the internet and compares the name, the state, the CQ zone, the ITU zone and the DX locator with your log. The number on the button is how many QSOs it checks: the whole log, or only the QSOs in the table after you clicked a kind. See "Kinds: Full internet check" below.
- **C: Show all kinds** shows all the QSOs again, after you clicked one kind.
- **D: Fix selected** writes the corrections you ticked. The kind you chose stays on show as long as it has QSOs left.
- **E: Fix** takes the correction. **Do not change** keeps the QSO as it is. You see these boxes only after you click a kind.
- **F: Edit** opens the whole QSO. For a duplicate contact it shows the two QSOs, one above the other, and you choose which one to keep. A double-click on the row opens the one QSO. When a QSO is wrong entirely, press **Delete QSO…** there. HolyLogger asks you first. **Undo** in the main window brings the QSO back, if it was in the log that is open there.
- **G: the ?** explains the problem of the row. When the QSO has more than one problem, the kind you chose is shown first, and the others are below it.
- **H: red** is what your log says now, and **green** is what it would become. When there is no correction to offer, type the right value in the lower half of the row.

More to know:

- Every kind of problem is answered by itself. When a QSO has two problems and you fix one, it stays in the list of the other one. **Do not change** hides only the problem you chose. If you edit the QSO later, it is checked again.
- Click a column title to sort the table by it. Click again to turn the order around. The triangle shows which column sorts, and in which direction.
- The other windows work while the Log Fixer is open, and you can log QSOs as usual. Only one Log Fixer can be open at a time.
- **Send email…** writes to the developers while the Log Fixer is open.

The next parts explain the 50 kinds of problems, each with its number: what the rule is, and what **Fix** does. **By hand** means that HolyLogger cannot know the right value, so only you can correct it.

## Kinds: callsign

The rule: a callsign has only letters, numbers and /.

1. **No callsign:** the callsign is empty. By hand.
2. **Damaged callsign:** there is an odd sign before or after the callsign. **Fix** takes it off.
3. **Callsign holds odd characters:** there is a space or an odd sign inside, like "DF1P I". **Fix** writes it without the sign: DF1PI. The row tells you if this callsign was found on QRZ.com or HamQTH.com. HolyLogger cannot know which callsign was really in the QSO, so the decision is yours. A callsign with brackets, like N1WON/P(KP2), is by hand.

The number of a listener, like UA3-15132, is good and is not shown.

## Kinds: date and time

4. **Unreadable date:** the date is empty, or it is not a date. By hand.
5. **Date in the future:** the date is later than today. By hand.
6. **Impossible date:** the date is before 1920. By hand.
7. **Impossible time:** the time is not between 00:00 and 23:59. By hand.

## Kinds: band and frequency

The rule: the frequency must be inside a ham band, and the band must be the band of the frequency.

8. **Frequency is outside the ham bands:** by hand. The row shows where the band starts and ends.
9. **No band:** the band is empty, but there is a frequency. **Fix** writes the band of the frequency.
10. **Band does not match the frequency:** for example 20M with 7.050. **Fix** changes the band, not the frequency. If the frequency is the wrong one, press **Edit** and correct it.
11. **No band and no frequency:** both are empty. By hand.

## Kinds: mode

The rule: the mode and the submode must be names from the official ADIF rules. Other programs may refuse a name that is not there.

12. **No mode:** the mode is empty. By hand.
13. **Mode is not an official name:** for example PSK31. **Fix** writes it the official way: mode PSK, submode PSK31. DATA with the submode FT2 becomes mode MFSK, submode FT2. DATA or DIGI alone does not say which mode it was. Nobody can correct it, so it is not shown.
14. **Submode repeats the mode:** for example mode SSB, submode SSB. Fix by deleting only the submode. The QSO stays.
15. **Submode is not an official name:** the submode does not belong to this mode. By hand.

## Kinds: DX locator

The rule: a locator has 4, 6, 8 or 10 signs in the right order, like KM72 or KM72KC, and its place is in the country of the QSO.

16. **DX Locator: letter and number mixed up:** the letter O was typed for the number 0, or I for 1, or the other way round. **Fix** writes the right sign: KO8O becomes KO80. It is offered only when the place is then in the country of the QSO.
17. **DX Locator is wrong:** it is not written like a locator. The row says which sign is wrong.
18. **DX Locator does not match the entity:** no part of the locator square is in the country of the QSO, and it is more than 10 km away from it. A locator on a border is good for both countries.
19. **Another DX Locator:** the locator in the log is good, but another one was found. It says where the station is today, and not always where it was then. **Fix** writes it.
20. **No DX Locator:** the locator is empty, and one was found on the internet. **Fix** writes it.

You see the last two only after you press **Full internet check**.

For a wrong locator, HolyLogger looks for the right one by itself, in this order:

- First, when the locator has one sign too many, it tries the locator without the last sign.
- Then on QRZ.com, and after it on HamQTH.com. A station like SM6/DL1HTW is looked up with its full callsign first, and then with its home callsign.
- When nothing is found, you can **fix by deleting** the wrong locator: tick **Fix**. The QSO stays in the log. If you know the right locator, type it in the row instead.
- A station that worked from another country, like EA6/DK5ON, often has no right locator: usually only its home is known.
- HolyLogger does not take the locator from another QSO with the same station in your log: the station may have been in another place then.
- When the station gives the same place as your log on its own page, the locator is good, and the QSO is not shown. Example: KL7YK is a callsign of Alaska, but the station is in Texas.
- When no answer comes from the internet, nothing is deleted. Press **Full internet check** to try again. It stops when QRZ.com refuses more questions and HamQTH is not set, and it tells you why.

## Kinds: a park, island or summit in the comment

The rule: an IOTA, SOTA, POTA or WWFF number should be in its own field, not in the comment. A QSO that already has such a number in its field is not checked.

21. **Reference sitting in the comment:** the comment is only the number. **Fix** moves it to the right field.
22. **WWFF park in the comment:** the comment holds a WWFF park, maybe with other words or a small mistake, like WWFF-0041 for 4XFF-0041. The row shows the name of the park. **Fix** puts the park in the WWFF field, and the comment stays as it is.
23. **Comment holds a … reference:** there are other words beside the number, or the park is not in the WWFF list. By hand.

## Kinds: country

HolyLogger works out the country from the callsign **and the date of the QSO**, because a callsign can belong to one country today and to another one years ago. It asks two lists, **cty.dat** and **Club Log**. Club Log knows the dates. When the two do not agree, HolyLogger proposes the one that fits the callsign and the date better.

HolyLogger also has a few rules of its own, and they are stronger than the two lists:

- **ARRL dates:** a country counts only from the day the ARRL counts it. Example: Montenegro from 28 June 2006.
- **KG4:** with two letters after the 4 it is Guantanamo Bay. Any other KG4 is United States.
- **Russian callsigns:** the number and the letters tell European Russia, Asiatic Russia and Kaliningrad apart.

A country is counted by its **country code**, a number, and not by its name. So a name and a code can be wrong one without the other:

24. **Different entity — safe to accept:** cty.dat and Club Log agree on another country. **Fix** writes it.
25. **Different entity — needs a decision:** the two lists do not agree, or only one of them has an answer. Press **?** on the row before you tick **Fix**.
26. **Different entity — our rule decides:** one of the three rules above gave the answer. The **?** says which one.
27. **Wrong country code:** the name is right, but the code is of another country. **Fix** corrects the code.
28. **No country code:** the code is empty. **Fix** adds it.
29. **No country:** the name is empty. **Fix** adds it.
30. **Wrong country name:** the code is right, but the name is of another country. **Fix** corrects the name.
31. **Country spelled differently:** the country and the code are right, and only the name is written another way. Nothing counts wrong, so you can leave it.
32. **Country name: capital letters:** every word should start with a capital letter. **Fix** changes only the letters: israel or ISRAEL becomes Israel. Small words like "of" stay small: Isle of Man.
33. **Wrong continent:** the continent is not the one of the country. **Fix** corrects it.
34. **Entity did not exist on QSO date:** the country in the log had already ended. If the date or the country is wrong, correct it with **Edit**. If the whole QSO is wrong, tick **Fix** on its row: **Fix** deletes the QSO from the log. These rows are ticked one by one, there is no box for all of them. When HolyLogger can offer the right country, it is in one of the kinds above, and the QSO is not offered for deleting.
35. **Entity did not count yet on QSO date:** the ARRL did not count the country yet on that day. By hand.
36. **Club Log: operation did not count:** Club Log says that this station did not count for DXCC on that date. It may still count for other awards, such as IOTA. Nothing is offered, and the QSO can stay in the log.
37. **Callsign of no known country:** neither Club Log nor cty.dat knows a country for this callsign on that date, for example D1WA. It is often a typing mistake. By hand: correct the callsign with **Edit**, or tick **Do not change** when it is right.
38. **Impossible CQ zone:** the CQ zone in the log does not exist in the country of the QSO, for example zone 28 for the Czech Republic, which is all in zone 15. Where the country has only one zone, **Fix** writes it. Where it has more, such as Russia, the row tells which zones it has, and you correct it by hand.
39. **Impossible ITU zone:** the same, for the ITU zone.

When **Fix** changes the country, the code, the continent and the zones change with it.

For a callsign with a stroke, like M/ON4CJK, the country may be the one before the stroke or the one after it. When your log has one of the two, HolyLogger leaves it as it is, unless Club Log lists this exact callsign as another country.

Some stations keep their callsign when they move: N4GN was in Kentucky, and later in Puerto Rico. Club Log knows the dates of most of them. When Club Log does not know the callsign, and only cty.dat, which has no dates, says another country, HolyLogger leaves the country as it is in your log.

The lists can be wrong for a single station. If you know better, for example from a QSL card, put the right country in the QSO and tick **Do not change**. This problem is then not shown again for this QSO, as long as you do not edit it.

## Kinds: a QSO that is in the log twice

40. **Duplicate contact:** two QSOs are the same contact when the callsign, date, band, mode and minute are the same, and you made both under the same callsign of your own. The same station worked once with your own callsign and once with the callsign of an activity is two contacts. PSK31 and PSK63 in the same minute are two contacts too: two different submodes are never duplicates. When only one of the two QSOs has a submode, they are the same contact. When the two QSOs are not the same, you see them one above the other and choose which one to keep. Yellow: the two say different things. Green: missing or shorter in the other QSO, and the QSO that stays gets it. **Tools > Remove Duplicates** finds them too.

This is how it is fixed:

- The QSO with more details stays. Every detail that only the other one has, like the RST, the name or a confirmation, is moved to it. Then the other one is deleted.
- When the two say different things, you see both QSOs, one above the other, with the differences in yellow. Choose in **Keep** which one stays.

## Kinds: LoTW does not agree

After a check of LoTW in **Tools > Statistics & Confirmations**, HolyLogger may tell you that LoTW holds a QSO of yours with another detail. The Log Fixer then opens with only these QSOs.

Green is what the other station wrote in LoTW, and **Fix** puts it in your log. Tick it only where you think that LoTW is right.

41. **LoTW logged another band:** for example 40M in your log, and 20M in LoTW.
42. **LoTW logged another mode:** for example SSB in your log, and CW in LoTW.
43. **LoTW logged another entity:** the country code in LoTW is another one. **Fix** changes the country, its code, the continent and the zones.

The time is not compared, because the clocks of two stations often differ by a minute or two.

## Kinds: Full internet check

These kinds, and the kinds 19 and 20, are shown only after you press **Full internet check**. With all the kinds on show, choose **Every QSO**. After you clicked a kind, only the QSOs in the table are checked, and the line above the table tells what was found. Each thing found is a kind of its own, with its own explanation: click it, and answer its QSOs. HolyLogger looks up each callsign once on QRZ.com, and on HamQTH.com when QRZ.com has no locator. Nothing changes in your log until you tick **Fix**.

A big log takes long: 17,000 callsigns can take more than an hour. You do not have to wait. Click the main window or any other window and work as usual. You can also minimize the Log Fixer.

- The Log Fixer shows how many callsigns are checked, and about how long it will still take. A bar at the bottom of the main window fills with green meanwhile, and shows the time left too.
- **Stop** ends the check. What was found so far stays.
- At the end, the bar is orange and says **Internet check finished**. Click it, and the Log Fixer opens with the results.
- Do not close the Log Fixer before the end: what it found would be lost. It asks you first.
- You can change or delete a QSO in another window meanwhile. The Log Fixer sees it before it writes anything, and never writes old values over yours.

44. **No name:** the name is empty or N/A, and one was found on QRZ.com or HamQTH.com. **Fix** writes it.
45. **No state:** a QSO with the USA has no state, and one was found on QRZ.com. **Fix** writes it. The WAS award needs it.
46. **No CQ zone:** the zone is empty, and one was found. **Fix** writes it. The WAZ award needs it.
47. **No ITU zone:** the zone is empty, and one was found. **Fix** writes it.
48. **Another state:** the state in the log is not the one that was found.
49. **Another CQ zone:** the CQ zone in the log is not the one that was found. A zone that the country does not have is never offered: European Russia has no CQ zone 29.
50. **Another ITU zone:** the ITU zone in the log is not the one that was found. Here too, only a zone that the country has is offered.

The last three, and **Another DX Locator**, are yellow: **please check**. The internet says where the station is today, and maybe it lived in another place when you made the QSO. Tick **Fix** only when you think that the internet is right. Tick **Do not change** when your log is right.

The state and the zones are taken only from the page of the same callsign. For a station away from home, like K1ABC/4, they are not offered.

A name that is already in your log is never changed. When no name is found, the QSO is not shown, and you can type the name yourself: right-click the QSO in the Log Workshop and click **Edit & Full View**.

# Potential Certificates

Open **Tools > Statistics & Confirmations** and click **Potential Certificates**. You see the certificates of ARRL, eQSL and QRZ.com, and the WAZ (Worked All Zones) certificates of CQ, and how close you are to each one.

- Click a certificate to see its report. **What to do next** tells you what is missing. In lists of entities, the entity number is beside the name.
- **What to do next** says how many confirmed ones you still need on each band, which QSOs you did not upload yet, and which QSOs with the USA have no state. It also tells you what the ARRL has already granted you, and when the days of an award are over.
- A table shows how many are confirmed on each band and in each mode. Click a number in it, and its QSOs open in the Log Workshop.
- In the DXCC certificates, a gold **G** under **Granted** means that the ARRL has granted the entity.
- For **DXCC**, click **Show the entities by band**, and for **WAS**, click **Show the 50 states by band**. You see every entity or state on every band: a green ✔ is confirmed, an orange **W** is worked and waits for a QSL, a red ✖ is not worked. In the ARRL DXCC awards, a gold **G** is granted by the ARRL. Click **G**, ✔ or **W** to see the QSOs. 60 m is there only for the eQSL and QRZ awards, because the ARRL does not count it. Click the top of a column to sort by it.
- **CQ WAZ** is for the 40 CQ zones: in any mode, in one mode, on one band, and on five bands together. HolyLogger counts a zone when LoTW confirms it. Paper QSLs and eQSLs also count for the award, if you send them to the WAZ award manager. CQ magazine has stopped, but the award goes on.
- Click **Alert me in the cluster**, and the spots you still need for this certificate get a green frame.

To see what the ARRL has granted you, click the **LoTW** folder and press **Get All LoTW Confirmations**. It downloads your whole LoTW history and what the ARRL has granted, in one press. The **Granted** column in the LoTW folder then shows a gold **G** too. For only what the ARRL has granted, click the **ARRL Granted DXCC Award** folder and press **Get All ARRL Granted DXCC**. It is much faster.

# HolyLogger On The Air

HolyLogger On The Air is a web page that shows who is on the air with HolyLogger now, with the frequency and the mode. To open it, choose **Links > HolyLogger On The Air**.

The small button at the top right of the main window, left of the settings gear, turns this on and off for you:

- **Green**: it is on, and the page shows you.
- **Gray**: it is off.

The same choice is in **Tools > Options > General**: **Send heartbeat to HolyLogger On The Air**.

# Writing to the developers

1. Choose **Help > Support > Send mail to the developers**.
2. Fill in your name, your callsign, your email and a subject.
3. Write what happened, or what you would like. You can write in any language.
4. To add a picture, paste it with Ctrl+V, drag it in, or click **Add picture...**.
5. Click **Send**. The error log goes with the mail, to help us find the fault.

You can go on using the log while the mail window is open. The Log Manager can stay open too, so you can look at it while you write. If you close HolyLogger before you sent the mail, it asks you first.

To read a message again, choose **Help > Support > Messages you sent**. The newest is first. Click a message to see its text and its pictures. Click a picture to see it full size. Our answers are not there: they come to your own mail.
