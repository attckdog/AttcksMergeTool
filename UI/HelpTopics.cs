namespace AttcksMergeTool.UI;

/// <summary>The text of the Help page in the settings. The README says the same at greater length.</summary>
internal static class HelpTopics
{
    /// <summary>A line that starts with "- " is shown as a bullet.</summary>
    public static readonly (string Title, string[] Lines)[] All = [
        ("Getting started", [
            "- Open the Library page here and add the folders your videos and funscripts are in. Click OK, and the library fills in.",
            "- Double-click a video to play it.",
            "- To use a device, pick its COM port on the Device page here, then click Connect Device in the player.",
            "- For more room, click the button at the top left, or press Ctrl+B, to shrink the menu to icons. Do it again to bring the names back.",
            "- Point at almost any button or setting to see what it does.",
            "A funscript belongs to the video of the same name: Scene.funscript goes with Scene.mp4, even in another folder. "
            + "Files such as Scene.roll.funscript and Scene.twist.funscript are its extra axes."
        ]),
        ("Library", [
            "- Search looks for every word in names, authors and tags. The dropdowns beside it narrow the list by script, length and date.",
            "- Select several videos with Ctrl or Shift, then use Tags or Add to Playlist. Right-click for everything else.",
            "- L marks a favorite. Delete flags a video to be deleted later; nothing goes until you click Delete Flagged and confirm.",
            "- Playlists and tags remember where a file is, so a video you move or rename outside the app drops out of them.",
            "- Click a heading down the left, such as Authors, to hide or show what is under it.",
            "- To see larger pictures side by side, choose Grid on the Library page here. Previews can also play there, all the time or as you point.",
            "- Only one of several copies of the same video is shown. Point at it to see where the others are, or show them all from the Library page here.",
            "- If something new is missing, click Rescan.",
            "- If pictures are missing or wrong, use Force Generate Thumbnails on the Library page here."
        ]),
        ("Player", [
            "- When a video ends, the next one listed under Up next starts. Shuffle plays them in a random order, each once.",
            "- The script is drawn under the picture. Click it to jump to that moment.",
            "- Chapters and bookmarks from the video and the script are marked on the seek bar. The Chapters button lists them.",
            "- The video plays on while you look around the library or tools, with its controls along the bottom."
        ]),
        ("Your device", [
            "- If it moves late, raise the script offset; if early, lower it. The , and . keys change it as you watch.",
            "- Set how far each axis may travel on the Axes page. With the device connected, Preview lets you try the limits out.",
            "- Motion makes up movement for axes a script leaves out. Turn it off for an axis by setting it to None.",
            "- Pausing holds the device still, and then eases it to rest if auto-home is on. The Home button, or H, does so at once.",
            "- If it will not connect, close any other program using the port, check the cable, and click Refresh beside the port."
        ]),
        ("Several scripts for one video", [
            "A video can have scripts by different authors, so there is no need for a copy of the video for each.",
            "- In the player, click Script and choose Add Alternate Script. The script stays where it is.",
            "- Pick between them with the same button, or press V. Your pick is remembered.",
            "- Find Alternates, in Tools > Bulk Operations, looks for scripts you may want to add."
        ]),
        ("Merging videos", [
            "Tools > Merge Videos joins several videos, and their funscripts, into one of each.",
            "- Put the videos and scripts in the input folder, or pick another with the button above the list. Then click Refresh Files.",
            "- Set the order, trim any that need it, and click Start Merge. Merge Funscript Only skips the videos, and is quick.",
            "- To merge a playlist, open it in the library and use Playlist > Merge This Playlist.",
            "- Encoding needs ffmpeg. The Test buttons on the Paths & Tools page here check that it is found."
        ]),
        ("Bulk Operations", [
            "Works through many files at once. Each job lists what it found, and changes nothing until you tick rows and click the last button.",
            "- Find Matches: renames scripts that are named almost like a video.",
            "- Find Axis Files: puts separate axis files inside their main script.",
            "- Find Alternates: adds other scripts for a video that has one.",
            "- Find Duplicate Videos: takes extra copies of a video out of the library, and keeps their scripts.",
            "- History: lists what was done, and can undo it."
        ]),
        ("If something goes wrong", [
            "- A video has no script: check that the names match, or try Find Matches in Tools > Bulk Operations.",
            "- ffmpeg is not found: install it, then restart the PC, or choose ffmpeg.exe and ffprobe.exe on the Paths & Tools page here.",
            "- Encoding fails at once: the graphics card may not support the format. Turn off AV1, or NVENC, on the Encoding page here.",
            "- The player will not start: keep the libvlc folder next to the app.",
            "- Anything else: report it from the About page here, with crash.log if there is one."
        ])
    ];
}
