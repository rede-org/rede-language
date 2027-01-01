# Rede Glossary

Every word and symbol with a defined meaning in Rede. Capabilities cannot add to or change this list: they are written using it.

## Format

One section per entry, grouped by category. Each entry uses the same fields:

| Field | Meaning |
|---|---|
| **Kind** | `keyword`, `symbol`, `literal form`, `word form`, `built-in type`, `reserved name`, `contextual word` (a word reserved only in certain positions), or `comment delimiter` |
| **Spelling** | The exact characters. For literal and word forms, a description or pattern. |
| **Token** | The token kind in `Lexing/Token.cs` (`TokenKind.…`), assigned when implemented; or the trivia kind (`SyntaxTriviaKind.…`) for text that isn't a token, such as comments |
| **Meaning** | What the word or symbol denotes, in Contextual Programming terms |
| **Used in** | The grammar rules that use it, by ID, linked to [Grammar.md](Grammar.md) |
| **Example** | A short snippet |
| **Since** | Language version that introduced it |
| **Status** | `Draft`, `Specified` or `Implemented` |
| **Notes** | Optional: rationale, alternatives rejected, related entries |

Use the entry's spelling as its heading so it can be linked, e.g. `Glossary.md#context`. For symbols that don't make usable headings, use the symbol's name, e.g. `Glossary.md#double-colon`.

---

## Comments

### Backtick

- **Kind:** comment delimiter
- **Spelling:** `` ` `` (backtick, U+0060). A backtick opens a comment, and the next backtick closes it.
- **Token:** none. Comments aren't tokens; they are kept in the syntax tree as `SyntaxTriviaKind.Comment` trivia, so tools reproduce them exactly.
- **Meaning:** Everything from a backtick through the next backtick is a **comment**: text for readers, with no effect on what the program means or does.
- **Used in:** [G-LEX-1](Grammar.md#g-lex-1)
- **Example:**
  ```rede
  `A comment.`

  `A comment
   across several lines.`
  ```
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:**
  - A comment may span any number of lines.
  - Comments don't nest, and there is no escape: a comment can't contain a backtick, because the first backtick after the opening one closes it.
  - Comments may appear anywhere whitespace may, including inside a declaration's description.
  - `//` and `/* */` have no meaning in Rede. A line-comment form (text after two backticks) was considered and deferred.

---

## Words and names

### Word

- **Kind:** word form
- **Spelling:** a letter or `_`, followed by any letters, digits or `_` (Unicode letters and digits allowed).
- **Token:** `TokenKind.Word`
- **Meaning:** The building block of names and data names. Keywords are words reserved by the language.
- **Used in:** [G-LEX-2](Grammar.md#g-lex-2), [G-NAME-1](Grammar.md#g-name-1), [G-DATA-3](Grammar.md#g-data-3)
- **Example:** `Position`, `x`, `_count2`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** A word can't start with a digit, so `2D` is not a word (the number `2` followed by the word `D`). In a description, `2D` is an ordinary description word.

### Name

- **Kind:** word form
- **Spelling:** one or more words separated by spaces, on one line, e.g. `Some Num`, `first name`.
- **Token:** none of its own; a sequence of `TokenKind.Word` tokens.
- **Meaning:** Identifies something. A declaration's name (`Some Num`, `Output Hello World`) identifies a context, record or operation; a data or parameter name (`first name`, `input name`) identifies a value within one. A name is referred to by its exact words, spaces included, wherever it is used (for example after `as`).
- **Used in:** [G-NAME-1](Grammar.md#g-name-1), [G-DATA-1](Grammar.md#g-data-1), [G-DATA-2](Grammar.md#g-data-2), [G-DATA-3](Grammar.md#g-data-3), [G-OP-2](Grammar.md#g-op-2), [G-VAL-2](Grammar.md#g-val-2), [G-VAL-4](Grammar.md#g-val-4)
- **Example:** `Some Num`, `Position`, `Console Message`, `first name`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** By convention every word of a declared name is capitalized (`Some Num`), so it stands out from lowercase prose ("some num"), and data and parameter names are lowercase (`first name`). The language doesn't enforce either convention, but name matching is case-sensitive, so it matters. Keywords can't be words of a name.

---

## Keywords

Keywords are lowercase and case-sensitive: `Context` is an ordinary word.

### `context`

- **Kind:** keyword
- **Spelling:** `context`
- **Token:** `TokenKind.ContextKeyword`
- **Meaning:** Declares the construct as a **context**: a container for potentially persistent, changeable data. Only contexts can be evaluated and manipulated by operations and behaviors, and contexts can't be part of other contexts or records.
- **Used in:** [G-DATA-1](Grammar.md#g-data-1)
- **Example:** `Position :: Num, Num : context x, y.`, `Log Settings :: context.`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** A context with no data (`Log Settings :: context.`) is called a **flag**: it exists only to enable functionality.

### `record`

- **Kind:** keyword
- **Spelling:** `record`
- **Token:** `TokenKind.RecordKeyword`
- **Meaning:** Declares the construct as a **record**: organized data for use within contexts, or for local manipulation within an operation. A record is written exactly like a context but can't be evaluated.
- **Used in:** [G-DATA-1](Grammar.md#g-data-1)
- **Example:** `Point :: Num, Num : record x, y.`
- **Since:** 0.1.0
- **Status:** Implemented

### `itself`

- **Kind:** keyword
- **Spelling:** `itself`
- **Token:** `TokenKind.ItselfKeyword`
- **Meaning:** Names a type's **primary value**: the data value the type adapts. It can be omitted when a declaration has a single type and no default; it's needed to give that value a default, or to name it alongside other data values. Since 0.2.0, in the new value of an `is` statement, it is the value being replaced.
- **Used in:** [G-DATA-3](Grammar.md#g-data-3), [G-IS-1](Grammar.md#g-is-1)
- **Example:** `Some Num :: Num : context itself[-1].`
- **Since:** 0.1.0
- **Status:** Implemented

### `operation`

- **Kind:** keyword
- **Spelling:** `operation`
- **Token:** `TokenKind.OperationKeyword`
- **Meaning:** Declares the construct as an **operation**: procedural logic that occurs when its qualifications are met. Operations are never invoked directly; they occur when contexts they qualify for are evaluated, or in circumstances such as `when initialized`.
- **Used in:** [G-OP-1](Grammar.md#g-op-1)
- **Example:** `Output Hello World :: operation when initialized? evaluate "Hello World!" as Console Message.`
- **Since:** 0.1.0
- **Status:** Implemented

### `when`

- **Kind:** keyword
- **Spelling:** `when`
- **Token:** `TokenKind.WhenKeyword`
- **Meaning:** Begins a qualification: a statement of **when** an operation occurs.
- **Used in:** [G-OP-3](Grammar.md#g-op-3)
- **Example:** `operation when initialized?`
- **Since:** 0.1.0
- **Status:** Implemented

### `initialized`

- **Kind:** keyword
- **Spelling:** `initialized`
- **Token:** `TokenKind.InitializedKeyword`
- **Meaning:** In `when initialized`, the circumstance of the application starting. An operation qualified `when initialized` occurs at startup.
- **Used in:** [G-OP-3](Grammar.md#g-op-3)
- **Example:** `operation when initialized?`
- **Since:** 0.1.0
- **Status:** Implemented

### `evaluate`

- **Kind:** keyword
- **Spelling:** `evaluate`
- **Token:** `TokenKind.EvaluateKeyword`
- **Meaning:** A runtime command: tells the runtime to perform the operations qualified by the context, or contexts, that follow it, and waits for them to finish before the current operation continues. Operations are never invoked directly; evaluating a context is how procedural code causes them to occur.
- **Used in:** [G-EVAL-1](Grammar.md#g-eval-1)
- **Example:** `evaluate "Hello World!" as Console Message.`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** The book's `\evaluate` (not waiting for the operations) is not implemented yet.

### `as`

- **Kind:** keyword
- **Spelling:** `as`
- **Token:** `TokenKind.AsKeyword`
- **Meaning:** Treats a value as an instance of a context, or since 0.2.0 a record: `"Hello World!" as Console Message` is a `Console Message` whose primary value is the string.
- **Used in:** [G-VAL-2](Grammar.md#g-val-2)
- **Example:** `evaluate "Hello World!" as Console Message.`
- **Since:** 0.1.0
- **Status:** Implemented

### `before`

- **Kind:** keyword
- **Spelling:** `before`
- **Token:** `TokenKind.BeforeKeyword`
- **Meaning:** Places an operation before another one, or with `all` before every other, whenever both are considered for the same reason.
- **Used in:** [G-OP-5](Grammar.md#g-op-5)
- **Example:** `operation <answer> before Report?`
- **Since:** 0.3.0
- **Status:** Implemented

### `after`

- **Kind:** keyword
- **Spelling:** `after`
- **Token:** `TokenKind.AfterKeyword`
- **Meaning:** Places an operation after another one, or with `all` after every other.
- **Used in:** [G-OP-5](Grammar.md#g-op-5)
- **Example:** `operation <answer> after all?`
- **Since:** 0.3.0
- **Status:** Implemented

### `all`

- **Kind:** keyword
- **Spelling:** `all`
- **Token:** `TokenKind.AllKeyword`
- **Meaning:** After `before` or `after`: every other operation that can occur for the same reason.
- **Used in:** [G-OP-5](Grammar.md#g-op-5)
- **Example:** `operation <answer> before all?`
- **Since:** 0.3.0
- **Status:** Implemented

### `with`

- **Kind:** keyword
- **Spelling:** `with`
- **Token:** `TokenKind.WithKeyword`
- **Meaning:** A qualification: the named operation must have occurred for the same reason.
- **Used in:** [G-OP-6](Grammar.md#g-op-6)
- **Example:** `operation <order> with Accept Order?`
- **Since:** 0.3.0
- **Status:** Implemented

### `without`

- **Kind:** keyword
- **Spelling:** `without`
- **Token:** `TokenKind.WithoutKeyword`
- **Meaning:** A qualification: the named operation must not have occurred for the same reason.
- **Used in:** [G-OP-6](Grammar.md#g-op-6)
- **Example:** `operation <order> without Accept Order?`
- **Since:** 0.3.0
- **Status:** Implemented

### `default`

- **Kind:** keyword
- **Spelling:** `default`
- **Token:** `TokenKind.DefaultKeyword`
- **Meaning:** A qualification: the child occurs when no other child of its parent does.
- **Used in:** [G-OP-8](Grammar.md#g-op-8)
- **Example:** `Otherwise [Handle Count] :: operation default?`
- **Since:** 0.3.0
- **Status:** Implemented

### `verify`

- **Kind:** keyword
- **Spelling:** `verify`
- **Token:** `TokenKind.VerifyKeyword`
- **Meaning:** A qualification: what must be true when the operation is done. Otherwise the program stops.
- **Used in:** [G-RULE-2](Grammar.md#g-rule-2), [S-RULE-2](Semantics.md#s-rule-2)
- **Example:** `verify balance is in credit`
- **Since:** 0.3.0
- **Status:** Implemented

### `always`

- **Kind:** keyword
- **Spelling:** `always`
- **Token:** `TokenKind.AlwaysKeyword`
- **Meaning:** After a `;` in a context: what must be true for every context of this type. Otherwise the program stops.
- **Used in:** [G-RULE-1](Grammar.md#g-rule-1), [S-RULE-1](Semantics.md#s-rule-1)
- **Example:** `always this >= 0`
- **Since:** 0.3.0
- **Status:** Implemented

### `True`, `False`

- **Kind:** keywords
- **Spelling:** `True`, `False`
- **Token:** `TokenKind.TrueKeyword`, `TokenKind.FalseKeyword`
- **Meaning:** The two values of `Bool`.
- **Used in:** [G-VAL-9](Grammar.md#g-val-9)
- **Example:** `state(continue running) is False`
- **Since:** 0.3.0
- **Status:** Implemented

### `this`

- **Kind:** keyword
- **Spelling:** `this`
- **Token:** `TokenKind.ThisKeyword`
- **Meaning:** Begins a qualifier, and in its value is the context or record that is asked. In an `always`, it is the context. Before 0.3.0, it is an ordinary word.
- **Used in:** [G-QUAL-1](Grammar.md#g-qual-1)
- **Example:** `this is even : => this % 2 = 0`
- **Since:** 0.3.0
- **Status:** Implemented

---

## Symbols

### Double colon

- **Kind:** symbol
- **Spelling:** `::`
- **Token:** `TokenKind.DoubleColon`
- **Meaning:** Separates a declaration's name from its description.
- **Used in:** [G-PROG-1](Grammar.md#g-prog-1), [G-DATA-1](Grammar.md#g-data-1), [G-OP-1](Grammar.md#g-op-1)
- **Example:** `Position :: …`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** A description can never contain `::`. If one appears inside a description, the description was missing its `:` and the `::` begins the next declaration.

### Colon

- **Kind:** symbol
- **Spelling:** `:`
- **Token:** `TokenKind.Colon`
- **Meaning:** Ends a declaration's description and introduces the construct (`context`, `record` or `operation`).
- **Used in:** [G-PROG-1](Grammar.md#g-prog-1), [G-DATA-1](Grammar.md#g-data-1), [G-DATA-2](Grammar.md#g-data-2)
- **Example:** `… represented by Num and Num : context x, y.`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** Because the first `:` ends a description, a description can't contain a colon.

### Comma

- **Kind:** symbol
- **Spelling:** `,`
- **Token:** `TokenKind.Comma`
- **Meaning:** Separates the items of a list: data names, parameters, qualifications, statements, and contexts evaluated together.
- **Used in:** [G-DATA-3](Grammar.md#g-data-3), [G-OP-1](Grammar.md#g-op-1), [G-OP-2](Grammar.md#g-op-2), [G-OP-3](Grammar.md#g-op-3), [G-VAL-3](Grammar.md#g-val-3)
- **Example:** `context x, y.`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** Inside a description, commas are ordinary prose and are ignored.

### Period

- **Kind:** symbol
- **Spelling:** `.`
- **Token:** `TokenKind.Period`
- **Meaning:** Ends a declaration.
- **Used in:** [G-DATA-1](Grammar.md#g-data-1), [G-OP-1](Grammar.md#g-op-1), [G-LEX-3](Grammar.md#g-lex-3)
- **Example:** `Some Num :: Num : context.`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** A period directly between two digits is a decimal point, part of a number (`2.5`). Inside a description, periods are ordinary prose and are ignored.

### Square brackets

- **Kind:** symbol (paired)
- **Spelling:** `[` opens, `]` closes
- **Token:** `TokenKind.OpenBracket`, `TokenKind.CloseBracket`
- **Meaning:** Enclose a **stand-in**: a value that takes the place of another in specific circumstances. After a data name, the stand-in is the data value's default. Since 0.2.0, they also enclose the data given to a new instance: `Order [price[5]]`. Since 0.3.0, after an operation's name, they enclose the name of its parent: `Report Big [Handle Count] :: …`.
- **Used in:** [G-DATA-4](Grammar.md#g-data-4), [G-VAL-5](Grammar.md#g-val-5), [G-OP-7](Grammar.md#g-op-7)
- **Example:** `context x[-1], y[-1].`
- **Since:** 0.1.0
- **Status:** Implemented

### `is`

- **Kind:** keyword
- **Spelling:** `is`
- **Token:** `TokenKind.IsKeyword`
- **Meaning:** Gives data a new value, or gives a value a name.
- **Used in:** [G-IS-1](Grammar.md#g-is-1), [G-IS-2](Grammar.md#g-is-2)
- **Example:** `order(total) is order(quantity) * order(price)`
- **Since:** 0.2.0
- **Status:** Implemented

### `not`

- **Kind:** keyword
- **Spelling:** `not`
- **Token:** `TokenKind.NotKeyword`
- **Meaning:** Reverses the condition that follows it, or since 0.3.0 any `Bool`.
- **Used in:** [G-OP-4](Grammar.md#g-op-4), [G-VAL-10](Grammar.md#g-val-10)
- **Example:** `when not count = 0`
- **Since:** 0.2.0
- **Status:** Implemented

### `to`

- **Kind:** keyword
- **Spelling:** `to`
- **Token:** `TokenKind.ToKeyword`
- **Meaning:** Converts a number to text, on its own or as the primary value of a new context or record.
- **Used in:** [G-VAL-8](Grammar.md#g-val-8)
- **Example:** `score to Console Message`
- **Since:** 0.2.0
- **Status:** Implemented

### Braces

- **Kind:** symbol (paired)
- **Spelling:** `{` opens, `}` closes
- **Token:** `TokenKind.OpenBrace`, `TokenKind.CloseBrace`
- **Meaning:** Enclose one value for each of several data that are changed together.
- **Used in:** [G-IS-1](Grammar.md#g-is-1)
- **Example:** `position(x, y) is {1, 2}`
- **Since:** 0.2.0
- **Status:** Implemented

### Parentheses

- **Kind:** symbol (paired)
- **Spelling:** `(` opens, `)` closes
- **Token:** `TokenKind.OpenParenthesis`, `TokenKind.CloseParenthesis`
- **Meaning:** After a value, they enclose the name of a **detail**: one of the data inside that context or record. Anywhere else, they enclose a value that is worked out first.
- **Used in:** [G-VAL-6](Grammar.md#g-val-6), [G-VAL-7](Grammar.md#g-val-7)
- **Example:** `segment(start)(x)`, `visitor (first name)`, `(1 + 2) as Score`
- **Since:** 0.2.0
- **Status:** Implemented

### Minus sign

- **Kind:** symbol
- **Spelling:** `-`
- **Token:** `TokenKind.Minus`
- **Meaning:** Makes what follows it negative. Since 0.2.0 it also subtracts, between two values.
- **Used in:** [G-DATA-4](Grammar.md#g-data-4), [G-VAL-7](Grammar.md#g-val-7)
- **Example:** `itself[-1]`, `score - 1`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** The sign is a separate symbol, not part of the number, so `score -1` subtracts.

### Comparisons

- **Kind:** symbol
- **Spelling:** `=`, `<`, `>`, `<=`, `>=`
- **Token:** `TokenKind.EqualsSign`, `TokenKind.LessThan`, `TokenKind.GreaterThan`, `TokenKind.LessThanOrEqual`, `TokenKind.GreaterThanOrEqual`
- **Meaning:** Compare two values in a condition. Since 0.3.0, a comparison is a value too, which is a `Bool`.
- **Used in:** [G-OP-4](Grammar.md#g-op-4), [G-VAL-10](Grammar.md#g-val-10)
- **Example:** `when count > 0`
- **Since:** 0.2.0
- **Status:** Implemented
- **Notes:** `<` and `>` also enclose parameters and contexts evaluated together. `=` only compares: `is` changes a value.

### Value in text

- **Kind:** symbol (paired)
- **Spelling:** `\(` opens, `)` closes
- **Token:** `TokenKind.StringStart`, `TokenKind.StringMiddle` and `TokenKind.StringEnd`, which are the text around the values.
- **Meaning:** Inside a string, encloses a value that is written into it.
- **Used in:** [G-LEX-5](Grammar.md#g-lex-5)
- **Example:** `"Total: \(price * count)"`
- **Since:** 0.2.0
- **Status:** Implemented

### Arithmetic operators

- **Kind:** symbol
- **Spelling:** `+`, `*`, `/`, `%`, and `-` above
- **Token:** `TokenKind.Plus`, `TokenKind.Asterisk`, `TokenKind.Slash`, `TokenKind.Percent`
- **Meaning:** Add, multiply and divide two numbers. `%` gives what is left over after dividing a whole number of times. `+` also joins two texts.
- **Used in:** [G-VAL-7](Grammar.md#g-val-7)
- **Example:** `score + bonus * 2`
- **Since:** 0.2.0
- **Status:** Implemented

### Question mark

- **Kind:** symbol
- **Spelling:** `?`
- **Token:** `TokenKind.Question`
- **Meaning:** Ends an operation's qualifications and introduces its logic.
- **Used in:** [G-OP-1](Grammar.md#g-op-1)
- **Example:** `operation when initialized? evaluate …`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** An operation without logic has no `?` and ends with `.` directly.

### Angle brackets

- **Kind:** symbol (paired)
- **Spelling:** `<` opens, `>` closes
- **Token:** `TokenKind.LessThan`, `TokenKind.GreaterThan`
- **Meaning:** Enclose an operation's parameters: the names of the contexts it requires, in the order of the types in its description. After `evaluate`, they enclose contexts that are evaluated together.
- **Used in:** [G-OP-2](Grammar.md#g-op-2), [G-VAL-3](Grammar.md#g-val-3)
- **Example:** `Write Console Message :: writes a Console Message to the console : operation <message>.`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** In the book, `< >` builds an operable, which can also be named, passed on and declared as a type (chapter 5.2). Only the form after `evaluate` is implemented.

### `&&`

- **Kind:** symbol
- **Spelling:** `&&`
- **Token:** `TokenKind.AmpersandAmpersand`
- **Meaning:** Gives `True` if both sides are. The right side is worked out only if the left one is `True`. Applies before `||`.
- **Used in:** [G-VAL-10](Grammar.md#g-val-10)
- **Example:** `when count > 0 && count < 5`
- **Since:** 0.3.0
- **Status:** Implemented

### `||`

- **Kind:** symbol
- **Spelling:** `||`
- **Token:** `TokenKind.BarBar`
- **Meaning:** Gives `True` if at least one side is. The right side is worked out only if the left one is `False`.
- **Used in:** [G-VAL-10](Grammar.md#g-val-10)
- **Example:** `when count = 0 || count = 1`
- **Since:** 0.3.0
- **Status:** Implemented

### `;` (semicolon)

- **Kind:** symbol
- **Spelling:** `;`
- **Token:** `TokenKind.Semicolon`
- **Meaning:** Comes before each qualifier of a context or record, and each rule of a context.
- **Used in:** [G-QUAL-1](Grammar.md#g-qual-1)
- **Example:** `Some Num :: Num : context; this is even : => this % 2 = 0.`
- **Since:** 0.3.0
- **Status:** Implemented

### `=>`

- **Kind:** symbol
- **Spelling:** `=>`
- **Token:** `TokenKind.Arrow`
- **Meaning:** Separates the wording of a qualifier from its value.
- **Used in:** [G-QUAL-1](Grammar.md#g-qual-1)
- **Example:** `this is even : => this % 2 = 0`
- **Since:** 0.3.0
- **Status:** Implemented

---

## Literal forms

### Number

- **Kind:** literal form
- **Spelling:** one or more digits `0`–`9`, optionally followed by `.` and one or more digits.
- **Token:** `TokenKind.Number`
- **Meaning:** A numeric value written directly in source.
- **Used in:** [G-LEX-3](Grammar.md#g-lex-3), [G-DATA-4](Grammar.md#g-data-4), [G-VAL-1](Grammar.md#g-val-1)
- **Example:** `1`, `42`, `2.5`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** No sign (see [Minus sign](#minus-sign)), no exponent, no digit separators. `1.` is the number `1` followed by a period.

### String literal

- **Kind:** literal form
- **Spelling:** text between double quotes, on one line: `"Hello World!"`. Escapes: `\"` (quote), `\\` (backslash), `\n` (new line), `\t` (tab).
- **Token:** `TokenKind.String`
- **Meaning:** A `String` value written directly in source.
- **Used in:** [G-LEX-4](Grammar.md#g-lex-4), [G-VAL-1](Grammar.md#g-val-1), [G-DATA-4](Grammar.md#g-data-4)
- **Example:** `"Hello World!"`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** A backtick inside a string is part of the string, not a comment.

---

## Built-in types

### `Num`

- **Kind:** built-in type
- **Spelling:** `Num`
- **Token:** none; a name, matched where types are expected (e.g. in a description).
- **Meaning:** An exact number of any size, with or without a decimal point. In 0.1.0 it can only be a whole number. Default value: `0`.
- **Used in:** [G-DATA-2](Grammar.md#g-data-2), [G-DATA-4](Grammar.md#g-data-4), [G-VAL-1](Grammar.md#g-val-1)
- **Example:** `Some Num :: Num : context.`
- **Since:** 0.1.0
- **Status:** Implemented
- **Notes:** Every type has a default value; Rede has no null. `Num` has no largest or smallest value. The book calls this type `Int`; Rede keeps that name for a later type with a fixed size.

### `String`

- **Kind:** built-in type
- **Spelling:** `String`
- **Token:** none; a name, matched where types are expected.
- **Meaning:** A sequence of characters. Default value: `""` (empty).
- **Used in:** [G-DATA-2](Grammar.md#g-data-2), [G-DATA-4](Grammar.md#g-data-4), [G-VAL-1](Grammar.md#g-val-1)
- **Example:** `Console Message :: a String of text to show in the console : context.`
- **Since:** 0.1.0
- **Status:** Implemented

### Reserved type names

- **Kind:** reserved name
- **Spelling:** `Byte`, `Short`, `Int`, `Long`, `Float`
- **Token:** none; names, matched where types are expected.
- **Meaning:** Kept for number types that may come later. They mean nothing yet.
- **Used in:** [G-NAME-2](Grammar.md#g-name-2)
- **Example:** `Long Message :: a String : context.` A longer name may contain one.
- **Since:** 0.2.0
- **Status:** Implemented

### `Bool`

- **Kind:** built-in type
- **Spelling:** `Bool`
- **Token:** none; a name, matched where types are expected (e.g. in a description).
- **Meaning:** Whether something is so: `True` or `False`. Default value: `False`.
- **Used in:** [G-DATA-2](Grammar.md#g-data-2), [G-VAL-9](Grammar.md#g-val-9)
- **Example:** `App State :: whether the app runs, as a Bool : context continue running[True].`
- **Since:** 0.3.0
- **Status:** Implemented

---

## Added in 0.3.0

Each gets a full entry when its feature is built. The words are keywords only from 0.3.0 on, so earlier programs and capabilities can still use them in names.

| Word or symbol | Meaning | Rule |
|---|---|---|
