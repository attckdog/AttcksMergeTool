<img src="Assets/logo.png" alt="" width="128">

# Attck's Funscript & Video Merger

A Windows desktop app that joins a folder of videos and their funscripts into one video and
one funscript, with chapters, bookmarks and multi-axis scripts kept in sync.

Drop your scenes into a folder, arrange them in the order you want, hit **Start Merge**, and
you get a single video with a matching script that stays aligned from the first scene to
the last.

## Features

- **Library**: all your videos in one list or grid with pictures, searchable by name, author or tag, with
  playlists, favorites and your own tags. See [Library](#library).
- **Player**: plays videos with their funscripts and drives a TCode device in time with them.
- **Video and script merged together**: every scene is re-encoded to a common format and
  joined into one video. The merged script is placed against the real encoded lengths, so
  it stays in sync no matter how many scenes there are.
- **Chapters and bookmarks**: each scene becomes a chapter in the video and a bookmark in
  the funscript, named after its file.
- **Multi-axis support**: axes embedded in the main funscript and separate
  `{scene}.{axis}.funscript` files are both merged.
- **Transition gaps**: an optional short stretch of black between scenes, just long enough
  for the device to travel from where one scene ends to where the next starts without
  going faster than a speed limit you set.
- **Merge order control**: reorder scenes by hand, sort them alphabetically, or shuffle
  them.
- **Per-video trimming**: cut the start or end off any video. Its script is trimmed to
  match.
- **Injected voice audio**: mix random voice clips from your own audio packs over any
  video's audio, with separate volumes for the voices and the original sound.
- **Hardware encoding**: NVIDIA NVENC for AV1 or H.264, with software encoders as a
  fallback. Several scenes are encoded in parallel.
- **Metadata kept**: creators, performers, tags and notes from every source script carry
  over into the merged one.
- **Credits slides**: the video ends with slides crediting each scene: the creator and
  performers its funscripts name, and the performers of any voice clips injected into it.
  Four scenes to a slide, 1.5 seconds each, under a **Credits** chapter of their own.

## Requirements

- Windows 10 or 11
- [FFmpeg](https://ffmpeg.org/) (both `ffmpeg` and `ffprobe`). The easiest way to get it
  is to open a command prompt and run:

  ```
  winget install Gyan.FFmpeg
  ```

  If the app says it can't find ffmpeg afterwards, restart your PC so the new `PATH`
  takes effect, or point the app straight at `ffmpeg.exe` and `ffprobe.exe` in
  **Settings > Paths & Tools**.
- An NVIDIA GPU is optional but strongly recommended. It makes encoding much faster.

## Installation

1. Download the `AttcksMergeTool` zip from the latest
   [release](https://github.com/attckdog/AttcksMergeTool/releases).
2. Extract all of it to a folder of its own. The `Input` folder, settings and output are
   created there. Keep the `libvlc` folder next to the app: the player needs it.
3. Run `AttcksMergeTool.exe`.

The app is self-contained, so you don't need to install .NET.

## Finding your way around

Everything is in one window. The list on the left switches between **Library**, **Player** and
**Tools** (or press **Ctrl + 1**, **2** and **3**), and **Settings** is below it. A video plays on,
and a merge runs on, while you look at something else. When you leave the player with a video
loaded, a bar along the bottom keeps its controls at hand.

For more room, click the button at the top of that list, or press **Ctrl + B**, to shrink it to
icons. Do it again to bring the names back. The app remembers which you chose.

Point at almost any button or setting to see what it does. **Settings > Help** has a short guide.

## Merging videos

This is **Tools > Merge Videos**.

1. **Add your files.** Put the videos and their funscripts into the `Input` folder next to
   the app. Use **Open Input Folder** to jump there; it's created if it doesn't exist yet.
   To use another folder, click **Input Folder...** above the video list.
   A video and its script must share a file name:

   ```
   Input/
     SceneOne.mp4
     SceneOne.funscript
     SceneOne.roll.funscript     <- optional extra axis
     SceneTwo.mkv
     SceneTwo.funscript
   ```

2. **Refresh.** Click **Refresh Files** above the video list. Every detected video is listed with its length
   and how many axes its scripts have.
3. **Arrange.** Set the merge order with **Move Up** / **Move Down**, **Alphabetical** or
   **Random**.
4. **Trim (optional).** Select a video, tick **Enable Trimming**, enter the start and end
   times in seconds (an end of `0` keeps the rest of the video), and click
   **Apply to Selected Video**.
5. **Inject audio (optional).** Select a video, click **Choose Folders...** in the
   **Injected Audio** group, tick the voice folders to draw from, set the volumes and the
   gap between clips, and click **Apply to Selected** or **Apply to All**. See
   [Injected audio](#injected-audio).
6. **Name the output.** Enter an **Output Name**.
7. **Merge.** Click **Start Merge**. The log shows each step: the scripts are merged
   first, then each video is encoded, then everything is joined. Encoding is the slow
   part; longer videos take longer. To get just the script, click **Merge Funscript Only**:
   it uses the same order and trims but encodes no video.
8. **Collect the results.** When it finishes, **Open Export Folder** takes you to
   `{Output Name}.mp4` and `{Output Name}.funscript`. **View Funscript**, which appears in
   the toolbar, shows the merged script's axes.

You can **Cancel** a run at any time; temporary files are cleaned up either way.

## Injected audio

The app doesn't ship with any voice clips. Download a voice pack and put it in the `Audio`
folder next to the app.

### Getting the OpenNSFW voice pack

The [OpenNSFW Voice Pack](https://opennsfw.carrd.co/) is free, including for commercial work, as
long as you credit the pack and its performers (see [Credits](#credits)).

1. Download the pack from [opennsfw.carrd.co](https://opennsfw.carrd.co/). For questions, ask on
   the [OpenNSFW Discord](https://discord.gg/K53FpG4CBF) or message
   [@OpenNSFWSP on X](https://x.com/OpenNSFWSP).
2. Extract it so the `OpenNSFW VA` folder sits inside `Audio`, next to the app:

   ```
   AttcksMergeTool.exe
   Audio/
     OpenNSFW VA/
       Female/
         728Kaya [Kaya]/...
       Male/...
       README - OpenNSFW Voice Pack Terms.pdf
   ```

3. Read `README - OpenNSFW Voice Pack Terms.pdf`. You agree to its terms by using the clips.
4. Open the app. The library is scanned on launch. If the app was already open, click
   **Rescan** in the folder picker.

Other packs work the same way: give each pack its own folder under `Audio` and keep its folder
layout. The app indexes every `.mp3`, `.wav`, `.ogg`, `.flac`, `.m4a`, `.opus`, `.aac` and
`.wma` file in that folder and below it, and ignores everything else (PDFs, shortcuts,
readmes).

### Sorting a pack by sound type

The pack is organized by performer, and every performer names their folders differently. To
pick clips by type instead, for example "high-intensity female moans" across every performer,
sort it:

1. Open **Settings > Audio Sorting**. The pack and destination are filled in for you:
   `Audio\OpenNSFW VA` and `Audio\Sorted`.
2. Click **Preview** to see how many clips go in each folder. Nothing is written.
3. Click **Sort Pack** and confirm.
4. Click **Rescan** in the folder picker, then choose folders under `Sorted`.

The sorted folder is laid out as `Voice/Category/Intensity`:

```
Audio/
  Sorted/
    Female/
      Moaning/
        1-Low/
        2-Medium/
        3-High/
        4-Extreme/
      Muffled Moaning/...
      Breathing/...
      Orgasm/...
      Oral/...
      Dialogue/...
    Male/...
    Femboy/...
    Creature/
      Orc/...
      Werewolf/...
```

- **Voices**: Female, Male, Femboy, and Creature (split into Orc, Troll, Werewolf, Goblin,
  Monster and Alien).
- **Categories**: Moaning, Muffled Moaning (closed mouth, gagged, clenched teeth), Breathing,
  Orgasm, Post-Orgasm, Oral, Kissing, Dialogue, Laughing, Pain & Struggle, Growls & Roars,
  Sound Effects, Long Loops and Misc.
- **Intensity** comes from words like "high intensity", "soft", "rough" or "fast". Pitch
  ("High Pitch", "Deep voice") describes the voice, so it isn't counted as intensity. Clips
  with no intensity clue sit directly in their category folder. Choosing a category folder
  includes every level below it.
- Each clip keeps its performer in its name, such as `728Kaya [Kaya] - open mouth high 1.mp3`,
  so it can always be credited.

The pack itself isn't changed. The sorted folder holds hard links to the original clips, so it
takes no extra disk space. If the destination is on another drive, the clips are copied
instead. Raw takes that also come in a processed version, and exact duplicates, are left out.
Sorting again only adds clips that aren't there yet. `_manifest.csv` in the sorted folder
records where every clip went and why any were skipped.

The rules are tuned for the OpenNSFW pack. Other packs still sort, but expect more clips in
Misc or without an intensity.

### Mixing clips into a video

For each video you choose one or more folders. A folder includes everything below it, so
you can pick a whole pack, one voice actor, or one category. During the merge, clips are
drawn at random from the chosen folders and placed one after another with a random gap
between them, until the video (after trimming) runs out of room:

- **Voice %**: how loud the clips play (100 = their own level).
- **Original %**: how loud the video's own audio plays underneath. Lower it to let the
  voices stand out.
- **Gap min / max (s)**: the range the silence between two clips is picked from.

Only whole clips are placed, so none are cut off at the end of a scene. A clip doesn't
repeat until every clip in the chosen folders has played once. The log lists every clip
that was used and when it starts. Videos with no folders chosen keep their audio exactly as
it is.

Clip lengths are measured the first time a clip is picked and saved in `audio-index.json`
next to the app, so later runs don't measure them again. The library is scanned on launch.
After adding packs, use **Rescan** in the folder picker. The library folder can be changed
under **Settings > Paths & Tools**.

Per-video audio choices, like trims, last until the app is closed.

## Multi-axis scripts

Extra axes can be supplied in either of two ways:

- **Embedded** in the main funscript's `axes` list.
- **As separate files** named `{scene}.{axis}.funscript`, for example
  `SceneOne.twist.funscript`.

These axis names are recognised and mapped to their standard codes:

| Name  | Code |
|-------|------|
| surge | L1   |
| sway  | L2   |
| twist | R0   |
| roll  | R1   |
| pitch | R2   |

Any other axis name is passed through unchanged.

## Tools

**Tools** has a tab for each job: **Merge Videos** (see [Merging videos](#merging-videos)),
**Bulk Operations**, **Sort Videos by Script** and **Script Viewer**.

### Sort Videos by Script

Moves each video in a folder into a new folder by the scripting it has:

| Folder (default) | Videos that have |
|---|---|
| `Multi-Axis` | a per-axis file such as `Scene.twist.funscript`, or axes embedded in the main script. Only movement axes count (surge, sway, twist, roll, pitch). Other versions of a script, such as `Scene.easy.funscript`, and vibration or valve tracks don't |
| `Single-Axis` | only a main `Scene.funscript` |
| `No Script` | no funscript of their name anywhere searched |

1. Pick the **Video folder**. It starts on the Input folder.
2. **Add...** every folder that holds funscripts. Scripts beside the videos are always
   found, and subfolders of each script folder are searched unless you turn that off.
3. Rename the folders if you like. They're made inside the video folder unless you give a
   full path. Leave one blank to leave those videos where they are, or give two the same
   name to put both groups together.
4. **Preview** shows where every video would go and which axes were found. **Sort Videos**
   moves them.

Funscripts beside a video move with it so the pair stays together. Scripts in the other
folders are only read. A video whose name is already taken in its new folder stays where
it is. Every move is recorded in `_video_sort_manifest.csv` in the video folder, so it can
be undone. Tick **Include subfolders** to check the already-sorted folders again; a video
whose multi-axis script has turned up since then moves across. The tool remembers its
folders between launches.

### Bulk Operations

Works on many scripts at once, from one set of folders:

- **Find Matches** renames scripts to match their videos.
- **Find Alternates** adds other scripts to a video that already has one.
- **Find Axis Files** merges separate axis files into the main script.
- **Find Duplicate Videos** takes extra copies of the same video out of the library.

Each one lists what it found first. Nothing is changed until you tick rows and click the button
at the end of the row, which is named for the job.

#### History and undo

**History...** lists every run: when it was, what it did and to how many scripts. Select a run to
see each script, and a script to see its files. **Undo Selected...** and **Undo Whole Run...** put
them back as they were.

- A script that has been changed, moved or renamed since is left alone, and the list says why. If
  you merged a script and renamed it afterwards, undo the rename first.
- Alternates added from the library or the player aren't listed. Remove those there.
- It's kept in `%LOCALAPPDATA%\AttcksMergeTool\History`, not beside the app, so updating or
  rebuilding the app doesn't touch it. The folder also holds the only copies of the files from
  before a merge, and is never cleared for you. Merges from before this was added are moved there
  the first time you open History. Older renames are in `script-renames.csv` beside the app.

#### Fixing script names

A script is matched to a video only when the names are exactly the same. This tool finds
videos with no script whose name is close to a script that belongs to no video, and renames
the script to match. It catches cases like these:

| Video | Script | Match |
|---|---|---|
| `Fluorite – Caught You Staring` | `Fluorite - Caught You Staring` | Punctuation only (here, a dash) |
| `Cyberpunk Drive_1080p60FPS_FLAT` | `Cyberpunk Drive` | Tags only: resolution, frame rate, `AV1`, `remuxed`, `- 副本` and so on |
| `Lucy Cosplay JOI` | `Lucy Cosplay JOI DEMO` | Longer: one name has extra words on the end |
| `OOPS! stepsister ...` | `DickForLily - OOPS! stepsister ...` | Similar: most of the words are the same |

1. The **Video folders** and **Funscript folders** start as the player's. Add anything to
   leave out to **Skip folders**, such as a folder of videos waiting to be scripted.
2. Click **Find Matches**. Nothing is changed yet.
3. Matches that differ only by punctuation or tags are checked for you. Looser ones are
   listed unchecked for you to decide. When two scripts fit equally well, both are shown and
   neither is checked. Point at a row to see the full paths and the new names.
4. To check a match by eye, select it and click **Compare...**, or double-click it. The video
   plays with the script under it, as in the player, and the length of each is shown with how
   far apart they are. Every file's name is listed, axis files included, along with everything
   that is the same or different between the names. Click the script to jump to that moment.
   **Next Match** goes through the list, and the check box chooses the match on show.
5. Click **Rename Checked**.

The script's per-axis files, such as `Scene.roll.funscript`, are renamed with it, so a
multi-axis script stays complete. A row marked *left behind* has files that may belong to the
script but keep their old names: axis files in another folder, or files with an ending that
isn't a known axis. **Warnings** lists axis files with no main script. If a new name turns out to be taken, that script and its
axis files are all left as they were. Videos are never renamed.

Sometimes the script already belongs to another video that differs only by tags, such as a
second encode in another folder. Then the script is **copied** instead, so both videos have
it.

#### Finding alternate scripts

**Find Alternates** lists scripts whose name is close to a video that already has one. These may
be another author's version. If you duplicated a video to use a second script, that script is
listed too. Check a match with **Compare...**, tick the ones you want and click **Add Checked**.
You can then pick between them in the player; see [Alternate scripts](#alternate-scripts). No file is
renamed, moved or copied, and a script of the same size as one the video has is taken for a copy
and left out.

#### Removing duplicate videos

**Find Duplicate Videos** lists videos that are exactly the same file, whatever they are called and
whichever folder they are in. Videos that only look alike, such as another size or one with
subtitles, aren't listed. Each row is a copy to remove, with the one to keep beside it. Point at a
row to see both paths and what happens to the scripts.

- **Which is kept:** the one with the most script axes, then the one in most playlists and tags. To
  keep the other one instead, select the row and click **Keep the Other**.
- **Scripts:** if the copy has a different script, that script stays where it is and becomes an
  alternate of the kept video. If it's the same script, it goes with the copy.
- **Playlists, tags and favorites** switch to the kept video. A delete flag on the copy doesn't.
- Tick the copies to remove, or right-click and pick **Check All**, then click **Remove Checked**.
  Each copy is compared with the kept one byte for byte first, so many large videos take a while.
  You can cancel at any time; those already done stay done.

Nothing is deleted. Copies are moved to a `Removed Duplicates` folder on the same drive, just
outside your library folder, and can be put back from **History...**. **To free the space, delete
that folder yourself.** After that they can't be put back.

Only the folders listed at the top are searched. The line above the list says so if your library
has others.

#### Merging axis files into the main script

**Find Axis Files** lists the scripts in the same folders that have separate axis files. Click
**Merge Checked** to put those axes inside the main script, so there is one file per scene.

- It merges surge, sway, twist, roll and pitch, and files named for a channel such as `.L1` or
  `.V0`. Others, such as `.valve` or `.suck`, stay separate files.
- An axis file in another folder is found too, as long as only one main script has its name.
- Rows with a warning say what to look at when you point at them. Files whose name differs from
  the main script's, or whose length doesn't fit it, are left unchecked for you to decide.
  **View Script...** shows the main script with the axes it would get.
- An axis that is already inside the main script is never replaced.
- The separate axis files are removed. They are kept, with the main script as it was, so the
  merge can be undone from **History...**.
- A player that reads only separate axis files won't find the merged axes, so keep the files
  apart if you use one.

### Script Viewer

Shows every axis of a scene, one row each: a speed heatmap along the top, the stroke
waveform beneath it coloured by speed, and each axis's action count, maximum speed and
average speed (in position units per second, pauses left out). Grey is idle, teal and green
are slow, yellow to red are fast. Hover a row to read the time and position under the pointer.

Click **Open...** or drop a file onto the viewer. Any file of the scene will do - the video,
its main funscript or one of its per-axis files - and the rest are found beside it.

In **Merge Videos**, selecting a video in the list shows its script above the log. Drag
the bar between them to resize it; the height is remembered. Right-click a video and choose
**View Script** to open it in the script viewer instead.

## Library

The app opens on the library: every video in your folders, with a picture, who it is by, when it
was added, its length, how many axes its script has, how many scripts there are, and its tags.

To begin, click **Folders...** and add your **video folders** and **funscript folders**. There can
be any number of each, anywhere, and subfolders are searched unless you turn that off.

Double-click a video, or press Enter, to play it. **Play** and **Shuffle** play everything on show.

### What to show

Down the left of the library:

- **All Videos**, **Favorites**, and **Recently Added** (the last 30 days, newest first).
- **Playlists** and **Tags**. Click **+** to make one. Right-click one to rename or delete it.
- **Authors** of two or more videos. An author is the name in brackets that a file starts with,
  such as `[Studio] Scene.mp4` or `(Name) Scene.mp4`, or the creator its script records. To see
  the rest of one video's, right-click it and choose **More by**.

Click a heading, such as **Authors**, to hide or show what is under it. With the keyboard, move to
the heading and press Enter. What you hide stays hidden the next time you open the app.

### Searching and filtering

These narrow down whatever is on show, and work together:

- **Search** (**Ctrl + F**): every word must appear in the name, an author or a tag.
- **Script**: with one, multi-axis, single-axis, several scripts, or none.
- **Length** and **date added**. A video counts as added when its file arrived in its folder.
  **Added today** starts at midnight.

The last dropdown sets the order. **Clear** resets the filters. They are remembered between sessions.

### Copies of the same video

When the library is scanned, videos that are the same file are found by what is in them, whatever they
are called and wherever they are, and only one is shown. The count beside the title says how many are
hidden, and pointing at a video shows where its copies are.

- The one shown has the most script axes, then is in the most playlists and tags.
- **A script that only a hidden copy has isn't offered for the one shown.** To bring those scripts
  together, and remove the copies, use [Find Duplicate Videos](#removing-duplicate-videos).
- A playlist still shows every video you put in it, and so does the list of those flagged for delete.
- Only files of exactly the same size are compared, by a hash of four pieces of each. The hashes are
  kept in `player-hashes.json`, so each video is read once.
- To see them all, untick **Show only one of several copies of the same video** in **Settings > Library**.

### Tags

Tags are your own labels. Select videos (Ctrl-click, Shift-click, or **Ctrl + A** for all), click
**Tags ▾**, and pick a tag or **New Tag...**. Picking a tag that all of them have takes it off.
Tags are saved with the app's settings; your files are not changed. A tag goes with the file's
full path, so a video you move or rename loses its tags, playlists and favorite.

### List or grid

**Show videos as** in **Settings > Library** switches between a list, with one video to a line, and a
grid of larger pictures side by side. Everything works the same in both. In the grid the arrow keys
move sideways as well.

### Pictures

Pictures are made with ffmpeg, a fifth of the way into each video, or halfway if that one is all black
or all white. The rows you are looking at come
first and the rest follow in the background, except while a video plays. A large library takes a
while the first time. They are kept in `%LOCALAPPDATA%\AttcksMergeTool\Thumbnails`; you can delete
that folder, and they are made again.

If some are missing or wrong, click **Force Generate Thumbnails** in **Settings > Library**. It takes the
picture of every video again in the background, waiting while a video plays, and each old one stays
until its replacement is ready. Click **Stop** there to end it early.

For pictures that move, tick **Play a short preview when you point at a video's picture** in
**Settings > Library**. It shows five moments from along the video. Each preview is an
animated GIF, made the first time you point at that video, which takes a second or so, and kept in
the `Previews` folder inside `Thumbnails`. They take up to about 1 MB each.

To have them all move without pointing, tick **Always play the previews of every video on show**.
Only the videos you can see play. Any without a preview yet get one, one after another, except while
a video plays. This uses more memory and processor time, most of all with the grid on a large screen.

**Force Generate Previews**, on the same page, makes them for the whole library ahead of time, and again
for videos that have one. That takes longer than the thumbnails, and about half a gigabyte for every 1,000 videos.
Missing ones are made first, so you can stop it and carry on another day.

## Player

The player shows a video with its funscript, and drives a TCode device such as the SR6 in time
with it.

1. Start a video in the [library](#library). A script belongs to a video by name, just as for a
   merge, and scripts beside the videos are always found.
2. Its axes show under the picture with a playhead; click the rows to jump there. Untick
   **Show script** to hide them.
3. **Up next** lists what the library was showing when you started the video. When one ends, the
   next starts. Looking around the library doesn't change it until you play something else.
4. To use a device, choose its **COM port** in **Settings...**, then click **Connect Device**.
   Positions are sent as TCode over USB serial while the video plays. Pausing holds the
   device where it is; Stop, Home and Disconnect move every axis to its rest position.

### How a video finds its script

A script belongs to a video with the same name, wherever each one is. When several videos
share a name, each one uses its own scripts first. This handles packs that put variants of
one scene in sibling folders, each with its own script:

1. Scripts beside the video. If there are any, scripts beside another same-named video are
   never used, not even for an axis this variant lacks.
2. Scripts in the funscript folders.
3. Scripts beside another video of the same name. This is so a copy, for example one in a
   Favorites folder, still finds its script.

A video counts as multi-axis only if it has a movement axis besides the stroke. For names
that are close but not the same, use **Tools > Bulk Operations**.

### Chapters and bookmarks

The player shows the chapters in the video file together with the chapters and bookmarks in its
script, including those made in OpenFunscripter and the scene markers of a merge.

- They are marked on the seek bar and on the script; a dashed line is a bookmark. Point at either to
  see the name.
- **Chapters 3/12 ▾**, under the seek bar, lists them. Click one to jump to it. The button is there
  only when the video or its script has some.
- **Shift + N** and **Shift + P** go to the next and previous one. More than 3 seconds in, **Shift + P**
  goes back to the start of the current one first.

Where the video and the script mark the same place, within a second, it's listed once. Picking
another script changes the list to match. Reading a video's own chapters needs ffprobe.

### Alternate scripts

A video can have several scripts, for example by different authors, so there is no need to
copy the video for each one. The player counts these as scripts of `Scene.mp4`:

- **Named for it**: `Scene.funscript`, and any `Scene.{something}.funscript` where the
  something isn't an axis, such as `Scene.easy.funscript` or `Scene.Bob.funscript`. Axis files
  go with their own version: `Scene.Bob.roll.funscript` is the roll of `Scene.Bob.funscript`.
- **The same name in another folder**, unless it is only a copy (the same size).
- **Added by you**, whatever the name and wherever the file is. Click **Script ▾ > Add Alternate
  Script...** in the player, or right-click the video in the library and use **Script**. The files stay where they are.
  **Remove Alternate** undoes it. To find candidates, use **Find Alternates** in
  **Tools > Bulk Operations**.

While a video plays, **Script 1/3 ▾** picks between them, and **V** goes to the
next one. The author is shown when the script names one. The video keeps playing, and the device
is eased across to the new script. The player remembers the pick for each video, and merging a
playlist uses it. Choose **Several scripts** in the library to list these videos.

An added script is remembered by its full path, for every video of that name. If you move or
rename the script, add it again. Merging the `Input` folder doesn't use picks or added
scripts. There, `Scene.Bob.funscript` still counts as an axis called `Bob`, so keep other
versions out of that folder.

### Large libraries

The app saves what it found in `player-library.json`, so the library appears as soon as the
app opens instead of after a full scan. Then it checks in the background for changes. It
reads only each folder's date and lists again only the folders where files were added,
removed or renamed. You can turn the check off in
**Settings > Library**.

**Rescan** lists every folder again. Use it if a change was missed, for example when a
script was saved over in place, or on a FAT32 or exFAT drive, which may not update folder
dates.

### Motion learned from your scripts

Most scripts only move the stroke. **Motion** makes up movement for the other axes, and
**Learned** motion takes it from your own multi-axis scripts:

1. Open **Settings > Motion**, find the axis and click **Change...**.
2. Set **Motion** to **Learned - moves from your own scripts**.
3. Click **Learn from My Scripts**. This reads every funscript in the player's folders and
   changes none of them. With thousands of scripts it takes around half a minute. You only do
   it once, for all axes; do it again when you have added scripts worth learning from.
4. Click **OK**, and set the other axes you want the same way.

Learning keeps short passages, eight strokes long, where an axis clearly moves in time with
the stroke. When an axis has no script, passages from scenes of similar speed and stroke
length are played in time with the current script's strokes. Axes are given moves from the
same passage where possible, so they work together. Movement is made smaller on strokes faster than
the passage was written for.

With no stroke script to follow, it runs at the pace set by **Stroke if no script**. For
stronger or gentler movement, change the axis's **Scale**. The patterns are saved in
`motion-patterns.json` next to the app; delete the file to forget them.

#### Exporting it as funscripts

To merge, edit or share learned motion, or use it in another player, write it to files: select
one or more videos in the library, right-click and choose **Export Learned Motion...**.

- Files such as `Scene.twist.funscript` are made beside the video's main script, for the axes
  set to **Learned** in Settings, or for every learned axis if none is.
- Axes that already have a script are left alone, and no file is ever replaced. To export an
  axis again, delete its file first.
- **Scale**, **Invert**, limits and the rest of an axis's device settings are not written into
  the file. They apply when it is played, as with any script.
- The files are tagged `generated-motion`, and **Learn from My Scripts** ignores them. A merge
  carries the tag over, so the extra axes of a merged script made with them are ignored too.

Lengths, axes and authors are read in the background after a scan and remembered in
`player-cache.json`, so later scans are quick.

### Shuffle

Click **Shuffle** in the library, or tick **Shuffle** in the player (**R**), to play in a random
order. It picks only from the videos up next. Every video plays once before any repeats.
**Previous** goes back through what played, and **Next** goes forward again. Shuffling goes on
without end, except that a playlist stops once all of it has played, unless playlists repeat.

This leaves the list's order alone. To mix a playlist for good, use **Playlist ▾ > Shuffle Order**.

### Playlists

A playlist plays in its own order, so **Next**, **Previous** and the move to the next video when
one ends all follow it.

- **Make one** with the **+** beside **Playlists**, or select videos and use **Add to Playlist ▾ >
  New Playlist...**.
- **Add videos** by selecting them and using **Add to Playlist ▾**. A video is in a playlist only
  once.
- **Put them in order** with **Alt + Up / Down**, or **Move Up** / **Move Down** in the
  right-click menu. **Playlist ▾ > Shuffle Order** mixes the whole playlist.
- **Remove from Playlist** in the right-click menu takes videos out; the files aren't touched.
- **Repeat Playlists** in the **Playlist ▾** menu starts again from the top after the last video.

#### Merging a playlist

**Playlist ▾ > Merge This Playlist** opens the playlist in **Tools > Merge Videos**, in its order, with
the output named after it. Arrange, trim and add audio as usual, then click **Start Merge**.

- The videos and scripts are used where they are. Nothing is copied into the `Input` folder.
- All of the playlist is included, whatever the search and filters hide. Videos with no
  funscript are left out of the merge unless you turn off **Skip videos with no funscript** in
  **Settings > Merge**.
- Two videos of the same name in different folders each keep their own script and trim.
- **Refresh Files** picks up axis files added since. **Back to Input Folder** closes the playlist
  and brings back the list you had before.

Like other per-video settings, an open playlist is not remembered when the app closes. The
playlist itself is; later changes to it show up when you merge it again.

#### Searching within a playlist

The search and filters still work on a playlist, and the line beside its name says how many
videos they hide. The order dropdown doesn't apply to a playlist. A video that isn't in the library
just now, for example on an unplugged drive, stays in its playlists and comes back when the
drive does. Videos sent to the Recycle Bin with **Delete Flagged...** are taken out of every
playlist. Playlists are saved with the app's settings.

### Favorites and deleting

Press **L** to mark a video as a favorite (★), or click its star in the library. Press **Delete**
to flag it for delete (✕). In the library these act on the selected videos, and in the player on
the one playing. Pressing the key again removes the mark. **Delete Flagged...**, which appears in
the library once something is flagged, lists the flagged videos, then sends them to the
Recycle Bin together with any funscripts in the same folder. A network drive has no Recycle Bin, so
videos on one are deleted for good; the app warns you first. Scripts in your separate
funscript folders are not touched, nor are scripts added to another video as an alternate.

### Keys

Press **F1**, or click **Keys**, to see this list in the player. Each key's effect is shown
briefly over the picture. In the library, play / pause (Space), stop, next (N), previous (P), shuffle,
mute and the device keys still reach the player.

| Key | Action |
|---|---|
| Space, K | Play / pause |
| S | Stop |
| Left / Right | Back / forward 5 seconds |
| Shift + Left / Right | 1 second |
| Ctrl + Left / Right | 30 seconds |
| Home / End | Start / last 5 seconds |
| 0-9 | Jump to 0%-90% |
| N, Page Down / P, Page Up | Next / previous video |
| Shift + N / Shift + P | Next / previous chapter or bookmark |
| R | Shuffle on / off |
| Up / Down | Volume |
| M | Mute |
| [ / ] / = | Slower / faster / normal speed |
| F, F11 | Fullscreen |
| Escape | Leave fullscreen, or give the keys back from the list or search box |
| C | Show / hide the script |
| V | Next script, for a video with several |
| , / . | Script offset -25 / +25 ms |
| Ctrl + D | Connect / disconnect the device |
| H | Home the device |
| L | Favorite |
| Delete | Flag for delete |
| Ctrl + F | Search the library |
| Alt + Up / Down | Move the selected video up / down its playlist, in the library |
| Ctrl + 1 / 2 / 3 | Library / player / tools |
| Ctrl + B | Shrink the menu on the left to icons, or bring the names back |

When the list has focus, the arrow keys, Page Up, Page Down, Home, End and Enter move
through it as usual. When the search box has focus, the keys type into it.

Device settings:

| Setting | What it does |
|---|---|
| Baud rate | 115200 for the SR6 unless you changed its firmware |
| Raise DTR/RTS | Leave off. On many ESP32 boards, the SR6's included, it restarts the board |
| Updates per second | How often positions are sent (default 60) |
| Script offset | Positive sends positions earlier, to make up for a device that lags the picture |
| Axes | Untick an axis to leave it alone; the slider's two bars limit how much of its travel a script uses, and **Preview**, shown while the device is connected, moves the axis by hand between them |

After a start, a seek or a resume, the device is given 0.6 seconds to reach the script
rather than being asked to jump there at once.

The player uses [VLC](https://www.videolan.org/) to play video, so it plays anything VLC
does. VLC's files sit in the `libvlc` folder next to the app, so keep that folder with it.

## Settings

Click **Settings** at the bottom left, or **Settings...** in the player. The tabs down the left are:

| Tab | Settings |
|---|---|
| Library | Video and funscript folders, checking them for changes, hiding copies, list or grid, moving previews, making every thumbnail or preview again |
| Device | COM port and connection, script offset, curve between points, auto-home |
| Axes | Which axes are used, and each one's limits, rest position, scale, speed limit and offset |
| Motion | Movement made up for axes a scene has no script for |
| Merge | Default output name, transition gaps on/off, maximum axis speed, whether to skip videos without a funscript, credits slides on/off, which file extensions count as video |
| Encoding | NVENC on/off, AV1 or H.264, quality and presets, target resolution (default 1920x1080), frame rate (default 60), number of parallel encodes, audio bitrate/channels/sample rate |
| Paths & Tools | Temp, output and audio library folders; whether to scan subfolders of the input folder; locations of `ffmpeg` and `ffprobe` if they aren't on your `PATH` |
| Audio Sorting | Sort a voice pack into Voice / Category / Intensity folders (a tool, not a setting) |
| Application | Remember window size, scan on launch, warn before overwriting an existing output, log font size |
| Help | A short guide to each part of the app, what to try when something goes wrong, and every key |
| About | Version, where the app keeps your files, credits (including every voice pack performer), and the full license text |

**Restore Page Defaults** resets the open tab only, and keeps your folders and COM port. While a merge
or another tool is running, you can still change the first four tabs; the rest wait until it's done.

AV1 gives smaller files. H.264 plays on more devices. Videos are letterboxed to the target
resolution rather than cropped or stretched.

Settings are saved to `settings.json` next to the app. Unexpected errors are recorded in `crash.log` beside it.

## Tips and troubleshooting

- **Videos without a script** are skipped by default. Turn off *Skip videos with no
  funscript* to include them as unscripted stretches.
- **Multiple scripts for one video** (other than per-axis files) need to be combined into
  one funscript before merging.
- **Keyframes past the end of a video** are dropped from the merge, and the log warns about
  it. This usually means the script has leftover points from editing.
- **Encoding errors with NVENC** usually mean the GPU or driver doesn't support the chosen
  codec. Older NVIDIA cards can't encode AV1, so switch to H.264 or turn NVENC off.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build -c Release
dotnet test AttcksMergeTool.Tests
```

To produce the self-contained build used for releases (the app plus its `libvlc` folder),
publish with the included profile:

```
dotnet publish -p:PublishProfile=FolderProfile
```

## Feedback

Found a bug or have a request? [Open an issue](https://github.com/attckdog/AttcksMergeTool/issues).

## Credits

Voice clips come from the [OpenNSFW Voice Pack](https://opennsfw.carrd.co/), used under
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). [CREDITS.md](CREDITS.md) lists every
performer, along with the pack's attribution rules. If you publish anything made with these
clips, credit the performers as **VA Pack** with their X handles, for example
`[Character Moans]: @chiyo1000nights OpenNSFW VoicePack`. Don't use the clips to train AI or
imitate a performer's voice. The credits slides at the end of a merged video do this for you:
each scene with injected voices names its performers by X handle as a voice pack.

## License

Copyright (C) 2025 attckdog. Licensed under the
[GNU General Public License v3.0](LICENSE) or (at your option) any later version.

FFmpeg is not bundled. It is installed separately and licensed by the FFmpeg developers.
