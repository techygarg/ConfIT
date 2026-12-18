// Cuts a readable piece out of an example file, so the homepage shows real lines.
//   after      optional: start looking at the first line that begins with this (a test name)
//   from       the line the excerpt starts at (compared trimmed)
//   lines      how many lines to take, or
//   untilBlank take up to the next blank line
// A marker that is not found throws: the example moved on, and the build must say so.
export function excerpt(raw, {file, after, from, lines, untilBlank}) {
  const all = raw.replace(/\r\n/g, '\n').split('\n');
  let start = 0;
  if (after) {
    start = all.findIndex((l) => l.startsWith(after));
    if (start < 0) throw new Error(`excerpt: "${after}" is not in ${file}`);
  }
  const first = all.findIndex((l, i) => i >= start && l.trim() === from);
  if (first < 0) throw new Error(`excerpt: "${from}" is not in ${file}${after ? ` after "${after}"` : ''}`);

  let end = first + 1;
  if (untilBlank) {
    while (end < all.length && all[end].trim() !== '') end += 1;
  } else {
    end = Math.min(all.length, first + lines);
  }
  const picked = all.slice(first, end);
  const indent = Math.min(...picked.filter((l) => l.trim() !== '').map((l) => l.match(/^ */)[0].length));
  return picked.map((l) => l.slice(indent)).join('\n').trimEnd();
}
