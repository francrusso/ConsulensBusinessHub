/** Avatar colours of colleagues in notes, comments and chat (Figma: the blue-grey shades of the header avatars). */
const staffPalette = ['#244a81', '#3864a0', '#5078ae', '#6b798c']

export function staffColor(name: string) {
  let hash = 0
  for (const ch of name) hash = (hash * 31 + ch.charCodeAt(0)) | 0
  return staffPalette[Math.abs(hash) % staffPalette.length]
}
