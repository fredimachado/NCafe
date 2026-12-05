// The text a book needs besides the site's own pages. Each language of the site that has a book has one file in this
// folder; index.ts lists them. The page titles, group names and pages themselves come from the site (../../.vitepress).
export interface BookLocale {
  // The site language's key in ../../.vitepress/locales/index.ts: 'root' for English, the folder name otherwise.
  site: string
  // Added to the PDF's file name: NCafe-v1.0.0-<file>.pdf.
  file: string
  // The BCP 47 language tag, set as <html lang> and in the PDF.
  lang: string

  title: string
  subtitle: string
  author: string
  // A lighter line under the author's name, on the cover only. The title page, the copyright line and the PDF's
  // metadata name the author alone.
  coverCredit: string
  // One sentence for the back of the title page and the PDF's subject.
  description: string
  keywords: string[]
  // A few words of thanks, as HTML, on a page of their own after the copyright page. The page has no title.
  thanks: string
  // The book's last page: a title, the author's photo (docs/book/author.jpg) and HTML about the author.
  aboutAuthor: { title: string; html: string }
  // The back of the printed cover, which only the print edition has (npm run book -- --print): a heading, then HTML.
  backCover: { heading: string; html: string }

  // Labels the book prints around the site's content.
  words: {
    cover: string
    contents: string
    part: string
    chapter: string
    figure: string
    version: string
    // "Version 1.0.0, published 4 December 2026", from the version and the date already formatted.
    edition: (version: string, date: string) => string
    // The line that says which commit the book was built from. dirty: the working tree had uncommitted changes.
    builtFrom: (commit: string, dirty: boolean) => string
    // Under a figure that moves on the website, followed by a link to the page that plays it.
    animated: string
  }

  // The copyright page, as HTML paragraphs. {site} and {repo} are replaced with links.
  colophon: string[]

  // The preface that opens the book, as HTML. {site} is replaced with a link to the website.
  preface: { title: string; html: string }

  // A sentence or two printed on each part's opening page, by the group keys in ../../.vitepress/structure.ts.
  parts: Record<string, string>
}
