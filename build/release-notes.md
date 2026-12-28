### What's new in 0.16.0
- **Render several jobs at once**: click the new square next to *Start jobs* (or Edit → Render settings) and pick 1 to 8. For every number it shows how long your list takes, the CPU load and what's recommended for your PC. You can change it while jobs are rendering, and the quality is the same no matter how many run at once
- **A tab for every render**, with its own color, progress and time left. The job's border in the list has the same color, and clicking a tab shows that job's output
- **Better progress**: the progress bar moves along with the renders instead of jumping when a file is done, and shows the time left. The message at the end tells how long it took and which jobs failed
- 2 pass can also be switched in the render settings (applied right away, like in the ffmpeg settings)
- Fixed: stopping while an mp3 was being made counted the cut off mp3 as done
- Fixed: two jobs with the same name and different 720p crfs were refused if their 480p crf was the same, even with 480 not ticked