# Rede Grammar Rulebook

The structure of every valid Rede code unit, and what each structure means. Words and symbols used here are defined in the [Glossary](Glossary.md).

## Notation

Rules use a compact EBNF:

| Notation | Meaning |
|---|---|
| `rule-name = … ;` | Defines a rule |
| `"word"` | Literal text: a keyword or symbol from the Glossary |
| `rule-name` | Another rule |
| `a , b` | `a` followed by `b` |
| `a \| b` | `a` or `b` |
| `[ a ]` | Optional `a` |
| `{ a }` | Zero or more `a` |
| `( a )` | Grouping |
| `? text ?` | A set of characters described in words |
| `WORD`, `NUMBER`, … | Token classes defined by the G-LEX rules and the Glossary |

Whitespace and comments ([G-LEX-1](#g-lex-1)) may appear between any two tokens unless a rule says otherwise. They separate tokens but are not part of any production.

## Rule format

One section per rule. The heading is the rule's **ID** and name. IDs are `G-<AREA>-<n>` and are never reused.

| Field | Meaning |
|---|---|
| **Syntax** | The EBNF production(s) |
| **Meaning** | What a construct of this shape declares or denotes, and how it relates to contexts and operations. Run-time behaviour belongs in Semantics. |
| **Semantics** | The [Execution Semantics](Semantics.md) rules that govern what it does at run time, by ID (none for purely declarative constructs) |
| **Constraints** | Rules a syntactically valid construct must also satisfy (checked by the analyzer); each becomes a diagnostic |
| **Valid examples** | Code that must be accepted |
| **Invalid examples** | Code that must be rejected, with the reason |
| **Produces** | What it contributes to the analyzed program (IR); assigned when implemented |
| **Feature** | The feature it belongs to in the [feature map](../Features/FeatureMap.html) |
| **Since** | Language version that introduced it |
| **Status** | `Draft`, `Specified` or `Implemented` |
| **Conformance** | Conformance case(s) covering it, under `tests/conformance/` |

Group rules by area: lexical structure first, then top-down: program structure, names, declarations (contexts and records, operations, behaviors, compositions, capability aliasing), conditions ("when"), ordering, procedural statements, expressions.

---

## Lexical structure

### G-LEX-1

**Comment**

- **Syntax:**
  ```ebnf
  comment           = "`" , { comment-character } , "`" ;
  comment-character = ? any character except "`" ? ;
  ```
- **Meaning:** A comment is text for readers. It may appear wherever whitespace may (before, after or between any two tokens, inside a description, or in an otherwise empty document) and may span any number of lines. It has no effect on what the program means or does, but it is kept in the syntax tree, so tools can preserve it when editing a program.
- **Semantics:** none
- **Constraints:**
  - A comment must be closed. An unclosed comment is an error (**RL0005**, reported at its opening backtick) and extends to the end of the document.
  - A comment can't contain a backtick: the first backtick after the opening one always closes it. Comments therefore don't nest, and there is no escape sequence.
  - A comment separates tokens: `` a`note`b `` is the two words `a` and `b`.
  - A backtick inside a string literal ([G-LEX-4](#g-lex-4)) is part of the string, not a comment.
  - A byte-order mark (U+FEFF) that begins a document is ignored, like whitespace. Anywhere else it is an unexpected character (**RL0001**).
- **Valid examples:**
  ```rede
  `A comment on its own line.`

  `A comment
   that spans lines.`

  ``
  ```
  The last line is an empty comment.
- **Invalid examples:**
  - `` `Never closed `` (no closing backtick): RL0005, and everything to the end of the document becomes part of the comment.
  - `// Not a comment`: `/` is not a Rede symbol (RL0001).
- **Produces:** nothing in the IR; `SyntaxTriviaKind.Comment` trivia in the syntax tree
- **Feature:** [L006](../Features/FeatureMap.html#L006)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `comments`, `unterminated-comment`

### G-LEX-2

**Words and keywords**

- **Syntax:**
  ```ebnf
  WORD         = word-start , { word-part } ;
  word-start   = ? a letter ? | "_" ;
  word-part    = ? a letter or digit ? | "_" ;
  ```
- **Meaning:** Words are the building blocks of names and data names. A word that spells a [keyword](Glossary.md#keywords) is that keyword instead. Keywords are case-sensitive, and all but `True` and `False` are lowercase, so `Context` is an ordinary word. `is`, `to` and `not` are keywords since 0.2.0, and `before`, `after`, `all`, `with`, `without`, `default`, `this`, `verify`, `always`, `True` and `False` since 0.3.0. A program or capability written for an earlier version can still use them in names.
- **Semantics:** none
- **Constraints:** none beyond the syntax. A declared name that contains a keyword is an error at that keyword (**RL1001**). Any other character outside a description or comment is an error (**RL0001**).
- **Valid examples:** `Position`, `x`, `_count2`, `Größe`
- **Invalid examples:** `#tag` (`#` is not a Rede character: RL0001)
- **Produces:** `TokenKind.Word`, or a keyword token
- **Feature:** [L006](../Features/FeatureMap.html#L006)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `context-declarations`, `capability-language-version`

### G-LEX-3

**Numbers and periods**

- **Syntax:**
  ```ebnf
  NUMBER = digit , { digit } , [ "." , digit , { digit } ] ;
  digit  = ? "0" to "9" ? ;
  ```
- **Meaning:** A number written directly in source. A period is part of a number only when it stands directly between two digits; every other period is the declaration terminator (outside descriptions, where periods are prose). The minus sign is not part of a number (see [G-DATA-4](#g-data-4)).
- **Semantics:** [S-NUM-1](Semantics.md#s-num-1)
- **Constraints:** none beyond the syntax. A number can have any number of digits. In language 0.1.0, one with a decimal point is an error (**RL9002**).
- **Valid examples:** `1`, `42`, `2.5`. In `x[1].` the period after `]` ends the declaration.
- **Invalid examples:** none at the lexical level; `1.` is the number `1` followed by a period.
- **Produces:** `TokenKind.Number`
- **Feature:** [L006](../Features/FeatureMap.html#L006)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `context-declarations`, `declaration-errors`, `num-values`

### G-LEX-4

**String literals**

- **Syntax:**
  ```ebnf
  STRING         = '"' , { string-character | escape } , '"' ;
  string-character = ? any character except '"', '\' and a line break ? ;
  escape         = '\' , ( '"' | '\' | "n" | "t" ) ;
  ```
- **Meaning:** A `String` value written in source. Escapes stand for a double quote, a backslash, a new line and a tab.
- **Semantics:** none
- **Constraints:**
  - A string must close on the same line (**RL0002**); an unclosed string ends at the line break.
  - Any other escape is an error (**RL0003**). `\(` starts a value ([G-LEX-5](#g-lex-5)).
- **Valid examples:** `"Hello World!"`, `""`, `"say \"hi\""`, `"line one\nline two"`
- **Invalid examples:** `"Hello` (unclosed: RL0002), `"\q"` (RL0003)
- **Produces:** `TokenKind.String`, whose value is the decoded text
- **Feature:** [L003](../Features/FeatureMap.html#L003)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `hello-world`, `operation-syntax-errors`

### G-LEX-5

**Text with values**

- **Syntax:**
  ```ebnf
  STRING = '"' , { string-character | escape | text-value } , '"' ;
  text-value = "\(" , value , ")" ;
  ```
- **Meaning:** `\( )` places a value in text. What is inside is worked out first and then turned into text. A value may contain strings of its own.
- **Semantics:** [S-TEXT-1](Semantics.md#s-text-1)
- **Constraints:**
  - The value must be a `String` or a `Num`, or a context or record whose primary value is one (**RL2018**, or **RL2010** if there is no primary value).
  - A value is required (**RL1009**), and its `)` must be there (**RL1001**).
  - The whole string still ends on the line it began on (**RL0002**).
  - A stand-in in a declaration can't contain values (**RL1013**).
  - It needs language 0.2.0 (**RL9002**).
- **Valid examples:** `"Total: \(price * count)"`, `"Hello \(visitor (first name))!"`
- **Invalid examples:**
  - `"\()"` (RL1009)
  - `"\(name"` (RL1001)
  - `"\(segment)"`, where `Segment` has no primary value (RL2010)
- **Produces:** `TokenKind.StringStart`, `StringMiddle` and `StringEnd`, and the `IrText` they become (its parts, each a `String`)
- **Feature:** [L017](../Features/FeatureMap.html#L017)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `text-with-values`, `text-with-values-errors`

---

## Program structure

### G-PROG-1

**Document**

- **Syntax:**
  ```ebnf
  document         = { declaration } ;
  declaration      = declaration-head , ( data-type-rest | operation-rest ) ;
  declaration-head = name , [ "[" , name , "]" ] , "::" , [ description , ":" ] ;
  ```
- **Meaning:** A Rede document is a sequence of declarations, in any order. Every declaration starts the same way: a name, `::`, and optionally a description ending with `:`. An operation can name its parent in brackets before the `::` ([G-OP-7](#g-op-7)). Then a keyword says what is declared: `context` or `record` ([G-DATA-1](#g-data-1)) or `operation` ([G-OP-1](#g-op-1)). Declarations from every document of a program (and from the capabilities it includes) share one set of names, and may refer to each other regardless of order or document.
- **No description:** when the first word after `::` is `context`, `record` or `operation`, the declaration has no description and no `:` (e.g. `Output Hello World :: operation …`, `Log Settings :: context.`). So a description can't begin with one of those words.
- **Semantics:** none
- **Constraints:** Anything that doesn't start a declaration is an error (**RL1002**); so is a word other than `context`, `record` or `operation` after the head (**RL1003**). Parsing resumes at the next declaration.
- **Valid examples:**
  ```rede
  Point :: Num, Num : record x, y.
  Position :: a Point : context at.
  ```
- **Invalid examples:** `. Point :: Num : record.` (the leading `.` doesn't start a declaration: RL1002)
- **Produces:** the program's declarations
- **Feature:** [L006](../Features/FeatureMap.html#L006)
- **Since:** 0.1.0
- **Status:** Implemented (behaviors, compositions and others will be added)
- **Conformance:** `context-declarations`, `declaration-syntax-errors`

---

## Names

### G-NAME-1

**Names**

- **Syntax:**
  ```ebnf
  name = WORD , { WORD } ;
  ```
- **Meaning:** A name identifies a declared thing (a context, record or operation), or a value within one (a data or parameter name). It is one or more words, separated by spaces, written **on one line**; a line break ends a name. Keywords can't be words of a name. A name is identified by its exact words, compared case-sensitively, so `Some Num`, `Some  Num` and `Some` + `Num` split by whitespace are the same name, while `some num` is not.
- **Semantics:** none
- **Constraints:**
  - Declared names are unique across the whole program, including capabilities, and can't reuse a built-in type's name (**RL2001**). Contexts, records and operations share one set of names.
  - Where a name refers to a declaration (e.g. after `as`), it must match a declared name exactly (**RL2008**).
  - By convention every word of a name is capitalized, so names stand apart from lowercase prose. This isn't enforced.
- **Valid examples:** `Position`, `Some Num`, `Plain Position`
- **Invalid examples:**
  ```rede
  Some Num :: Num : context.
  Some Num :: Num : record.
  ```
  The second declaration reuses the name (RL2001).
- **Produces:** the declaration's symbol id, `<origin>:<name>` (e.g. `$app:Some Num`, where `$app` is the application)
- **Feature:** [L006](../Features/FeatureMap.html#L006)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `context-declarations`, `declaration-errors`

### G-NAME-2

**Reserved type names**

- **Syntax:**
  ```ebnf
  reserved-name = "Byte" | "Short" | "Int" | "Long" | "Float" ;
  ```
- **Meaning:** These names are kept for number types that may come later, so that adding one never breaks a program. They mean nothing yet.
- **Semantics:** none
- **Constraints:**
  - None of them can be the whole name of a declaration (**RL2015**). A longer name may contain one.
  - As a word on its own in a description, one that isn't part of a declared name is an error (**RL2016**), whose message suggests `Num`.
- **Valid examples:** `Long Message :: a String : context.`
- **Invalid examples:**
  - `Long :: a String : context.`
  - `Count :: an Int : context.`
- **Produces:** nothing in the IR
- **Feature:** [L008](../Features/FeatureMap.html#L008)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `num-value-errors`

---

## Declarations

### G-DATA-1

**Context and record declaration**

- **Syntax:**
  ```ebnf
  data-type-declaration = declaration-head , data-type-rest ;
  data-type-rest        = ( "context" | "record" ) , [ data-names ] , { ";" , ( qualifier | always ) } , "." ;
  ```
- **Meaning:** Declares a **context** or **record** type named `name`. The description (optional, see [G-PROG-1](#g-prog-1)) says, in prose, what the type holds; the type names it mentions are the types of its data ([G-DATA-2](#g-data-2)). The data names that follow name those values in order ([G-DATA-3](#g-data-3)). Contexts and records are written identically; `context` or `record` decides which it is. Since 0.3.0, qualifiers ([G-QUAL-1](#g-qual-1)) and rules ([G-RULE-1](#g-rule-1)) can follow, each after a `;`. Declaring a type doesn't create an instance.
- **Semantics:** [S-MODEL-1](Semantics.md#s-model-1) (contexts versus records), [S-STATE-1](Semantics.md#s-state-1) (default values)
- **Constraints:** see G-DATA-2 to G-DATA-4. Syntax errors: a missing `::`, `:` or `.` (**RL1001**), a word other than `context`, `record` or `operation` after the `:` (**RL1003**). After an error, parsing resumes at the next declaration; a missing `.` never swallows the following declaration.
- **Valid examples** (from *A General Introduction to Contextual Programming*, 2.1, which writes `Int` for `Num`):
  ```rede
  `An adaptation of the built-in Num type.`
  Some Num :: Num : context.

  Position :: a 2D location represented by Num and Num : context x, y.
  Position :: Num, Num : context x, y.     `the same, less descriptive`

  Some Num :: Num : context itself[-1].
  Position :: a 2D location represented by Num and Num : context x[-1], y[-1].
  ```
  (Each pair shows alternative forms of one declaration; a program would contain only one of each.)

  `Log Settings :: context.` declares a context with no description and no data: a *flag*.
- **Invalid examples:**
  - `Position :: Num, Num : struct x, y.`: `struct` isn't `context`, `record` or `operation` (RL1003).
  - `Position :: Num, Num : context x, y` followed by another declaration: missing `.` (RL1001).
- **Produces:** `IrDataType` in the IR's `contexts` or `records`
- **Feature:** [L001](../Features/FeatureMap.html#L001)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `context-declarations`, `declaration-errors`, `declaration-syntax-errors`

### G-DATA-2

**Description and its types**

- **Syntax:**
  ```ebnf
  description      = { description-part } ;
  description-part = DESCRIPTION-WORD | DESCRIPTION-SYMBOL ;
  DESCRIPTION-WORD   = ? a run of letters, digits and "_" ? ;
  DESCRIPTION-SYMBOL = ? any other single character except ":" and "`" ? ;
  ```
  A description runs from the `::` to the first `:` after it, and may span lines.
- **Meaning:** The description says in prose what the type holds. **Only type names are read from it**: every name of a built-in type, record or context that appears in it, in order, is a type of the declaration's data. A type name matches a run of consecutive description words, separated only by whitespace or comments (not punctuation), that equals the name's words exactly and case-sensitively. Scanning left to right, the longest name starting at each word wins (`Some Num` rather than `Num`). Everything else in a description is ignored, including punctuation, periods, commas, quotes and numbers.
- **Semantics:** none
- **Constraints:**
  - A description can't contain `:`; the first one ends it. If a description contains `::`, its `:` is missing and the `::` begins the next declaration; the words just before the `::` on that line are that declaration's name (**RL1001** for the missing `:`).
  - Every occurrence of a type name counts, so mention types only where they're meant. Lowercase prose ("some num") never matches a capitalized name (`Some Num`).
  - A **context** can't be a type of another context or record: contexts can't be part of other contexts or records (**RL2003**, at the name in the description).
  - A **record** can't contain itself, directly or through other records (**RL2007**).
- **Valid examples:**
  ```rede
  Segment :: from one Point to another Point (approx. 2.5 units; not "some num") : context start, finish.
  Tally :: a Some Count, a Count and a Num : record total, other, extra.
  ```
  `Segment`'s types are `Point`, `Point`. `Tally`'s types are `Some Count`, `Count`, `Num`.
- **Invalid examples:**
  - `Holder :: holds a Some Num : record value.` where `Some Num` is a context (RL2003).
  - `Node :: a Node : record next.` (RL2007).
- **Produces:** the types of the `IrDataType`'s fields; each field's `typeLocation`; the normalized `description` text
- **Feature:** [L001](../Features/FeatureMap.html#L001)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `context-declarations`, `declaration-errors`, `declaration-syntax-errors`

### G-DATA-3

**Data names**

- **Syntax:**
  ```ebnf
  data-names = data-name , { "," , data-name } ;
  data-name  = ( name | "itself" ) , [ stand-in ] ;
  ```
- **Meaning:** Data names name the data values of the type, corresponding **in order** to the types found in the description. `itself` names the type's **primary value**, the value it adapts. When names are omitted and the description has exactly one type, that type is the primary value (an adaptation of it). When names are omitted and there are no types, the declaration has no data.
- **Semantics:** [S-STATE-1](Semantics.md#s-state-1)
- **Constraints:**
  - The number of data names equals the number of types; with no names there must be at most one type (**RL2002**).
  - `itself` names at most one data value (**RL2004**).
  - Data names are unique within a declaration (**RL2005**).
  - A data name must be a name (one or more words, on one line: `first name`) or `itself` (**RL1004**).
- **Valid examples:**
  ```rede
  Some Num :: Num : context.                 `one unnamed type: the primary value`
  Started :: a signal : context.             `no types, no data`
  Position :: Num, Num : context x, y.
  Input User Name :: the full name of the user as a String and a String : context
      first name, last name.
  ```
- **Invalid examples:**
  - `Pair :: Num and Num : context first.`: two types, one name (RL2002).
  - `Twice :: Num and Num : context itself, itself.` (RL2004).
  - `Same :: Num and Num : context x, x.` (RL2005).
- **Produces:** `IrField`s: name, type, whether it is the primary value, and location
- **Feature:** [L001](../Features/FeatureMap.html#L001)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `context-declarations`, `declaration-errors`

### G-DATA-4

**Stand-in defaults**

- **Syntax:**
  ```ebnf
  stand-in = "[" , ( [ "-" ] , NUMBER | STRING | "True" | "False" ) , "]" ;
  ```
- **Meaning:** Square brackets enclose a **stand-in**: a value that takes the place of another in specific circumstances. After a data name, the stand-in is that data value's **default**. Without a stand-in, a data value's default is its type's default (`Num`: `0`; `Bool`: `False`; a record: its own defaults). `-` makes the number negative.
- **Semantics:** [S-STATE-1](Semantics.md#s-state-1)
- **Constraints:**
  - The stand-in must suit the data value's type (**RL2006**): a `Num` needs a number, a `String` needs a string, a `Bool` needs `True` or `False` ([G-VAL-9](#g-val-9)), and a literal can't stand in for a record.
  - Only numbers, strings, `True` and `False` may appear in a stand-in for now (**RL1005**).
- **Valid examples:** `context itself[-1].`, `context x[-1], y[-1].`, `record count[3].`, `context text["Hello"].`, `context price[2.50].`
- **Invalid examples:**
  - `Ratio :: Num : context value["1.5"].`: text isn't a `Num` (RL2006).
  - `Half :: Num : context value[0.5].` in language 0.1.0: decimals came in 0.2.0 (RL9002), so `1.0` is refused there too.
  - `context x[y].`: a stand-in needs a number (RL1005).
- **Produces:** each `IrField`'s `default` and `isDefaultExplicit`
- **Feature:** [L001](../Features/FeatureMap.html#L001)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `context-declarations`, `declaration-errors`, `declaration-syntax-errors`, `num-values`

### G-QUAL-1

**Declaring qualifiers**

- **Syntax:**
  ```ebnf
  data-type-rest  = ( "context" | "record" ) , [ data-names ] , { ";" , qualifier } , "." ;
  qualifier       = "this" , phrase , ":" , [ parameter-names ] , "=>" , value ;
  phrase          = phrase-word , { [ "," ] , ( phrase-word | type-name ) } ;
  parameter-names = name , { "," , name } ;
  ```
- **Meaning:** A qualifier is a question about a context or record, asked in plain words and answered with a `Bool`. The phrase after `this` is its wording. `this` in the value is the context or record itself. Type names in the phrase are the types of the parameters, in order, as in a description ([G-DATA-2](#g-data-2)).
- **Semantics:** [S-QUAL-1](Semantics.md#s-qual-1)
- **Constraints:**
  - The value must be a `Bool`, or a context or record whose primary value is one (**RL2042**). It can use `this`, the parameters, types and literals.
  - The phrase holds only words and commas, and begins with a word that is not a type name. Keywords are allowed. A comma stands between two words (**RL1018**). Two type names need a word or a comma between them (RL1018).
  - The number of parameter names equals the number of types in the phrase (**RL2002**), and the names are unique (**RL2005**).
  - A type can't have two qualifiers with the same phrase, even if the types in it differ (**RL2043**).
  - A qualifier can't use itself, directly or through others (**RL2044**).
  - Without parameters, nothing is written between `:` and `=>`. `()` is an error (**RL1019**).
  - `this` is used only in the value of a qualifier, or in an `always` (**RL2047**), and the type's data only through it, as in `this(x)` (**RL2014** otherwise).
  - It needs language 0.3.0 (**RL9002**).
  - An operation can't have qualifiers.
- **Valid examples:**
  - `Some Num :: Num : context; this is even : => this % 2 = 0.`
  - `Position :: Num, Num : context x, y; this matches Num and Num : a, b => this(x) = a && this(y) = b.`
- **Invalid examples:**
  - `this is even : => this % 2`: the value is a number.
  - `this is even : () => this % 2 = 0`: remove the `()`.
  - `this is even, : => …`: a comma can't end a phrase.
- **Produces:** `IrQualifier` (`phrase`, `parameters`, `value`), one of the `qualifiers` of an `IrDataType`, and `IrThis`
- **Feature:** [L024](../Features/FeatureMap.html#L024)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `qualifiers`, `qualifiers-errors`

### G-RULE-1

**What always holds for a context**

- **Syntax:**
  ```ebnf
  data-type-rest = ( "context" | "record" ) , [ data-names ] , { ";" , ( qualifier | always ) } , "." ;
  always         = "always" , value ;
  ```
- **Meaning:** States what must be true for every context of this type, whichever operation creates or changes it. `this` is the context. A type can have several, and all must hold.
- **Semantics:** [S-RULE-1](Semantics.md#s-rule-1)
- **Constraints:**
  - The value must be a `Bool`, or stand for one, as after `when` (**RL1014**). It can use `this`, types and literals.
  - Only a context can have one (**RL2048**). A rule about a record belongs to the contexts that have it: `always this(start) is valid`.
  - It needs language 0.3.0 (**RL9002**).
- **Valid examples:**
  - `Balance :: Num : context; always this >= 0.`
  - `Balance :: Num : context; this is in credit : => this >= 0; always this is in credit.`
- **Invalid examples:**
  - `always is in credit`: it has to say what is in credit, which is `this`.
  - `Point :: Num : record x; always this(x) > 0.`: a record can't have one (RL2048).
- **Produces:** `IrRule`, one of the `rules` of an `IrDataType` (`always` in the JSON)
- **Feature:** [L026](../Features/FeatureMap.html#L026)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `rules`, `rules-errors`

---

## Operations

### G-OP-1

**Operation declaration**

- **Syntax:**
  ```ebnf
  operation-declaration = declaration-head , operation-rest ;
  operation-rest        = "operation" , [ condition ] , [ "?" , logic ] , "." ;
  condition             = parameters | qualifications | parameters , qualifications ;
  logic                 = statement , { "," , statement } ;
  statement             = evaluate-statement | change-statement | naming-statement ;
  ```
- **Meaning:** Declares an **operation**: procedural logic and a prescription of *when* it occurs. Its parts are its name, an optional description (which names the types of the contexts it requires, [G-OP-2](#g-op-2)), its parameters, its qualifications ([G-OP-3](#g-op-3)), and, after `?`, its logic: statements separated by commas. The parameters and qualifications are the operation's **evaluation condition**: they say when it occurs. Parameters or `when initialized` are required, since an operation without a condition could never occur. Only a child does without, because its parent decides when it is considered ([G-OP-7](#g-op-7)). An operation without logic has no `?` and ends with `.` directly; one declared in a capability is *external*, with its logic supplied per target by a binding. Whitespace and line breaks inside the declaration have no meaning; punctuation decides its structure.
- **Semantics:** [S-INIT-1](Semantics.md#s-init-1), [S-EVAL-1](Semantics.md#s-eval-1), [S-CAP-1](Semantics.md#s-cap-1), [S-ERR-1](Semantics.md#s-err-1)
- **Constraints:**
  - An operation must have parameters, `when initialized`, or a parent ([G-OP-7](#g-op-7)) (**RL1011**).
  - A statement is expected after `?` and after each `,` in the logic (**RL1008**).
  - Anything else before the final `.` is an error (**RL1006** where a qualification was expected, **RL1001** otherwise).
- **Valid examples** (from the book, 3.1):
  ```rede
  Output Hello World ::
      operation when initialized?
          evaluate "Hello World!" as Console Message.
  ```
  ```rede
  Write Console Message :: writes a Console Message to the console : operation <message>.
  ```
- **Invalid examples:**
  - `Hello :: operation? evaluate "Hello" as Console Message.`: nothing says when it occurs (RL1011).
  - `Hello :: operation when initialized? "Hello" as Console Message.`: the logic needs a statement such as `evaluate` (RL1008).
- **Produces:** `IrOperation`: description, parameters, qualifications, body (statements), whether it is external, and what it depends on
- **Feature:** [L002](../Features/FeatureMap.html#L002)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `hello-world`, `operation-errors`, `operation-syntax-errors`

### G-OP-2

**Parameters**

- **Syntax:**
  ```ebnf
  parameters = "<" , name , { "," , name } , ">" ;
  ```
- **Meaning:** Names the contexts the operation requires. Their types are the type names in the description ([G-DATA-2](#g-data-2)), and they correspond **in order**. The operation qualifies only when contexts of exactly those types are evaluated: one with [S-EVAL-1](Semantics.md#s-eval-1), several together with [S-EVAL-2](Semantics.md#s-eval-2).
- **Semantics:** [S-EVAL-1](Semantics.md#s-eval-1), [S-EVAL-2](Semantics.md#s-eval-2)
- **Constraints:**
  - The number of parameter names equals the number of types in the description (**RL2002**).
  - Parameter names are unique within the operation (**RL2005**).
  - Every parameter type must be a **context**, not a record or built-in type (**RL2009**).
  - A parameter name is a name: one or more words on one line (**RL1010**).
- **Valid examples:**
  ```rede
  Write Console Message :: writes a Console Message to the console : operation <message>.
  Request Input User Name :: asks the user their name to update an Input User Name : operation <input name>.
  ```
- **Invalid examples:**
  - `Show :: shows a Console Message : operation when initialized.`: one type, no parameter names (RL2002).
  - `Place :: places a Point : operation <point>.` where `Point` is a record (RL2009).
- **Produces:** the `IrOperation`'s `parameters` (name, type, locations)
- **Feature:** [L002](../Features/FeatureMap.html#L002)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `hello-world`, `operation-errors`

### G-OP-3

**Qualifications**

- **Syntax:**
  ```ebnf
  qualifications = qualification , { "," , qualification } ;
  qualification  = "when" , ( "initialized" | value )
                 | ( "before" | "after" ) , ( "all" | name )
                 | ( "with" | "without" ) , name
                 | "default" ;
  ```
- **Meaning:** Qualifications prescribe **when** the operation occurs. `when initialized` is a *circumstantial* qualification: it qualifies the operation when the application starts. A value is a condition, such as a comparison ([G-OP-4](#g-op-4)). `before` and `after` state an order ([G-OP-5](#g-op-5)), and `with` and `without` ask whether another operation occurred ([G-OP-6](#g-op-6)). `default` stands alone ([G-OP-8](#g-op-8)). More qualification forms, such as `where`, will be added from the book.
- **Semantics:** [S-INIT-1](Semantics.md#s-init-1), [S-INIT-2](Semantics.md#s-init-2)
- **Constraints:**
  - `when` must be followed by `initialized` or a condition (**RL1007**).
  - An operation with parameters can be qualified `when initialized` since 0.2.0 (**RL9002**). No two of the parameters can then have the same type (**RL2013**), because an application is started with at most one context of each type.
  - Anything other than a qualification, `?` or `.` after the parameters is an error (**RL1006**).
- **Valid examples:** `operation when initialized?`, `operation <settings> when initialized?`. A qualification may be repeated, and qualifications may be on separate lines.
- **Invalid examples:** `operation <count> when?` (RL1007)
- **Produces:** the `IrOperation`'s `qualifications` (`whenInitialized`, `condition`, `holds`, `with`, `without` or `default`), and its `ordering`
- **Feature:** [L002](../Features/FeatureMap.html#L002), [L009](../Features/FeatureMap.html#L009)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `hello-world`, `operation-errors`, `operation-syntax-errors`, `conditions`, `starting-with-contexts`, `starting-with-contexts-errors`

### G-OP-4

**Conditions**

- **Syntax:**
  ```ebnf
  qualification = "when" , ( "initialized" | value ) ;
  comparison = "=" | "<" | ">" | "<=" | ">=" ;
  ```
- **Meaning:** A condition is a qualification that compares two values, worked out from the contexts the operation requires. `not` reverses it. Since 0.3.0, any value that is a `Bool` can be a condition, and a comparison is one of them ([G-VAL-10](#g-val-10)). An operation with several qualifications needs all of them, and each is written with its own `when`.
- **Semantics:** [S-WHEN-1](Semantics.md#s-when-1)
- **Constraints:**
  - Only the operation's parameters, types and literals can be used.
  - Numbers can be compared in every way, and text and `Bool`s only with `=`. Both sides must be the same kind (**RL2022**). A context or record stands for its primary value (**RL2010** if it has none).
  - The value must be a comparison, or since 0.3.0 a `Bool` (**RL1014**). A comparison compares two values only (**RL1015**).
  - An operation needs parameters or `when initialized` as well (**RL1011**), or nothing would cause it.
  - It needs language 0.2.0 (**RL9002**).
- **Valid examples:** `operation <count> when count > 0?`, `operation <number> when number % 3 = 0, when not number % 5 = 0?`
- **Invalid examples:**
  - `when count`: a number isn't a condition (RL1014).
  - `when count = "0"`: a number and text (RL2022).
  - `when 0 < count < 5`: compare each separately (RL1015).
- **Produces:** `IrCondition` (whether it is negated, the comparison, and both sides), one of the `IrOperation`'s `qualifications`. Since 0.3.0, `IrHolds` for anything but a comparison of numbers or text.
- **Feature:** [L010](../Features/FeatureMap.html#L010)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `conditions`, `conditions-errors`

### G-OP-5

**Order**

- **Syntax:**
  ```ebnf
  qualification = ( "before" | "after" ) , ( "all" | name ) ;
  ```
- **Meaning:** States where the operation has its turn, compared with one other operation or with all others that can occur for the same reason: at the same startup, for the same `evaluate`, or under the same parent ([G-OP-7](#g-op-7)). It doesn't say that either of them occurs.
- **Semantics:** [S-ORD-2](Semantics.md#s-ord-2)
- **Constraints:**
  - The name must be that of an operation (**RL2008**, **RL2009**), which can belong to a capability.
  - Both operations must be able to occur for the same reason: both are `when initialized`, both require the same contexts, or both have the same parent (**RL2030**).
  - Orders can't contradict each other, directly or through other operations (**RL2031**). The message names every operation involved.
  - No operation can come after one that is `after all`, or before one that is `before all`, even one that shares that end (**RL2032**), and none can be both (**RL2033**).
  - An order isn't a reason to occur, so parameters, `when initialized` or a parent are still needed (**RL1011**).
  - It needs language 0.3.0 (**RL9002**).
- **Valid examples:**
  - `operation <response> after Capture Response?`
  - `operation <score> when score > 0, after all?`
- **Invalid examples:**
  - `First … before Second?` and `Second … before First?`: each comes before the other.
  - `Clean Up … after Report?`, where `Report` is `after all`: nothing comes after it.
- **Produces:** `IrOrdering` (`before`, `after`, `beforeAll` or `afterAll`, and the other operation if there is one), in the `IrOperation`'s `ordering`
- **Feature:** [L005](../Features/FeatureMap.html#L005)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `operation-ordering`, `operation-ordering-errors`

### G-OP-6

**Depending on another operation**

- **Syntax:**
  ```ebnf
  qualification = ( "with" | "without" ) , name ;
  ```
- **Meaning:** `with` needs the named operation to have occurred for the same reason, and `without` needs it not to have. Either places the operation after the named one.
- **Semantics:** [S-WITH-1](Semantics.md#s-with-1)
- **Constraints:**
  - The name and the order follow [G-OP-5](#g-op-5), as if `after` were written with the same name. So naming an operation that is `after all` is an error, and so is adding `before` with the same name (**RL2031**).
  - `with` and `without` can't name the same operation (**RL2034**).
  - It needs language 0.3.0 (**RL9002**).
- **Valid examples:**
  - `operation <order> with Accept Order?`
  - `operation <number> when number % 3 = 0, without Divisible By Fifteen?`
- **Invalid examples:**
  - `First … without Second?` and `Second … without First?`: each waits for the other.
- **Produces:** `IrDependence` (`with` or `without`, and the other operation), one of the `IrOperation`'s `qualifications`
- **Feature:** [L019](../Features/FeatureMap.html#L019)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `with-and-without`, `with-and-without-errors`

### G-OP-7

**Children of an operation**

- **Syntax:**
  ```ebnf
  declaration-head = name , [ "[" , name , "]" ] , "::" , [ description , ":" ] ;
  ```
- **Meaning:** The name in brackets is the operation's **parent**. The child occurs as part of its parent, and can use the contexts that the parent requires by the parent's names for them. A child can have children too. Indentation has no meaning.
- **Semantics:** [S-HIER-1](Semantics.md#s-hier-1)
- **Constraints:**
  - Only an operation can have a parent, and the parent must be an operation (**RL2008**, **RL2009**), which can belong to a capability. An operation has at most one parent (**RL2038**), and a context or record has none (**RL2035**).
  - A child has no parameters and can't be `when initialized`. Its parent decides both (**RL2036**). It needs no qualification. Its description is only prose, and the names of types in it mean nothing.
  - No operation can be its own parent, directly or through others (**RL2037**).
  - `before`, `after`, `with` and `without` on a child can name only other children of the same parent, and only they can name it (**RL2030**).
  - Names that the parent's logic gives to values can't be used (**RL2014**).
  - It needs language 0.3.0 (**RL9002**).
- **Valid examples:**
  - ```rede
  Handle Number :: handles a Count : operation <number>.

      Report Zero [Handle Number] :: operation when number = 0?
          evaluate "Nothing left." as Console Message.
  ```
- **Invalid examples:**
  - `Report Zero [Handle Number] :: reports a Count : operation <count>?`: a child has no contexts of its own.
- **Produces:** `IrChildOf` (the parent), the first of the `IrOperation`'s `qualifications`
- **Feature:** [L020](../Features/FeatureMap.html#L020)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `operation-hierarchies`, `operation-hierarchies-errors`

### G-OP-8

**Default child**

- **Syntax:**
  ```ebnf
  operation-rest = "operation" , "default" , [ "?" , logic ] , "." ;
  ```
- **Meaning:** The child that occurs when no other child of the same parent does.
- **Semantics:** [S-DEF-1](Semantics.md#s-def-1)
- **Constraints:**
  - It needs a parent (**RL2039**), and a parent has at most one (**RL2040**). A program can't add a second to a capability's operation.
  - It stands alone: no other qualification can be written with it (**RL2041**).
  - Its siblings can't name it in `before`, `after`, `with` or `without` (**RL2030**).
  - It is written without `when` (**RL1017**).
  - It needs language 0.3.0 (**RL9002**).
- **Valid examples:**
  - `Otherwise [Handle Number] :: operation default? evaluate "Something else." as Console Message.`
- **Invalid examples:**
  - `operation default, when number > 0?`: it has no conditions of its own.
  - `operation when default?`: `default` is written without `when`.
- **Produces:** `IrDefault`, one of the `IrOperation`'s `qualifications`
- **Feature:** [L021](../Features/FeatureMap.html#L021)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `default-operations`, `default-operations-errors`

### G-RULE-2

**What an operation verifies**

- **Syntax:**
  ```ebnf
  qualification = "verify" , value ;
  ```
- **Meaning:** States what must be true when the operation is done. It stands among the qualifications, but doesn't decide whether the operation occurs. An operation can have several, and all must hold.
- **Semantics:** [S-RULE-2](Semantics.md#s-rule-2)
- **Constraints:**
  - The value must be a `Bool`, or stand for one, as after `when` (**RL1014**). It can use the contexts that the operation was given, but not what its logic names.
  - It doesn't say when an operation occurs, so that has to be stated too (**RL1011**).
  - A `default` child can't have one, because `default` stands alone (**RL2041**). Its parent can.
  - It needs language 0.3.0 (**RL9002**).
- **Valid examples:**
  - `Charge :: a Balance, a Fee : operation <balance, fee> when balance covers fee, verify balance is in credit? balance is balance - fee.`
- **Invalid examples:**
  - `when verify balance >= 0`: `verify` takes the place of `when`.
  - `verify balance`: a number isn't a `Bool` (RL1014).
- **Produces:** `IrVerify`, one of the `IrOperation`'s `qualifications`
- **Feature:** [L026](../Features/FeatureMap.html#L026)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `rules`, `rules-errors`

---

## Procedural statements

### G-EVAL-1

**Evaluate statement**

- **Syntax:**
  ```ebnf
  evaluate-statement = "evaluate" , ( value | contexts-together | naming-statement ) ;
  ```
- **Meaning:** Tells the runtime to perform the operations qualified by the context that `value` produces, or by several contexts together ([G-VAL-3](#g-val-3)), and waits for them to finish before the current operation continues. It is the only way procedural code causes operations to occur. Since 0.2.0, `evaluate name is value` names a context and evaluates it ([G-IS-2](#g-is-2)).
- **Semantics:** [S-EVAL-1](Semantics.md#s-eval-1), [S-EVAL-2](Semantics.md#s-eval-2), [S-ORD-1](Semantics.md#s-ord-1), [S-CONC-1](Semantics.md#s-conc-1), [S-TERM-1](Semantics.md#s-term-1)
- **Constraints:**
  - Only contexts can be evaluated (**RL2012**); use `as` ([G-VAL-2](#g-val-2)) to treat a value as a context.
  - `evaluate` must be followed by a value (**RL1009**).
- **Valid examples:**
  ```rede
  evaluate "Hello World!" as Console Message.
  evaluate message.
  evaluate order is Order.
  ```
  The second evaluates an input context called `message` ([G-VAL-4](#g-val-4)).
- **Invalid examples:**
  - `evaluate "Hello".`: a `String` is not a context (RL2012).
- **Produces:** `IrEvaluate`
- **Feature:** [L003](../Features/FeatureMap.html#L003)
- **Since:** 0.1.0
- **Status:** Implemented (the book's `\evaluate`, which doesn't wait, comes later)
- **Conformance:** `hello-world`, `operation-errors`

### G-IS-1

**Changing data**

- **Syntax:**
  ```ebnf
  change-statement = target , "is" , ( value | "{" , value , { "," , value } , "}" ) ;
  target = name , { detail } , [ details ] ;
  details = "(" , name , "," , name , { "," , name } , ")" ;
  ```
- **Meaning:** Gives a new value to data of a context or record. The name alone stands for the primary value. `details` name several data of the same thing, which take the values in `{ }` in order. In a value, `itself` is what the target holds now.
- **Semantics:** [S-DATA-2](Semantics.md#s-data-2), [S-DATA-3](Semantics.md#s-data-3)
- **Constraints:**
  - The name must be one that the operation already has: a parameter or a named value. Otherwise the statement is [G-IS-2](#g-is-2).
  - The value must suit the type of what is changed (**RL2011**). A context changed by its name alone must have a primary value (**RL2010**).
  - There must be as many values as names, and `{ }` only with several names (**RL2023**). A name appears once (**RL2005**).
  - Only a name or its details can be changed (**RL1016**).
  - `itself` can't be used when several data are changed at once, or outside of a change (**RL2024**).
  - It needs language 0.2.0 (**RL9002**).
- **Valid examples:** `order(total) is order(quantity) * order(price)`, `score is score + 1`, `order(total) is itself + 1`, `position(x, y) is {1, 2}`
- **Invalid examples:**
  - `order(total) is "ten"` (RL2011)
  - `position(x, y) is {1}`: two names, one value (RL2023).
  - `score + 1 is 5` (RL1016)
- **Produces:** `IrChange` (each target as the `IrRead` of its place, or the `IrNamed` itself, and its value)
- **Feature:** [L015](../Features/FeatureMap.html#L015)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `changing-data`, `changing-data-errors`

### G-IS-2

**Naming a value**

- **Syntax:**
  ```ebnf
  naming-statement = name , "is" , value ;
  ```
- **Meaning:** Gives a value a name for the rest of the operation, if the operation doesn't have that name yet. The name keeps the type of its first value. As part of `evaluate`, it names a context and evaluates it.
- **Semantics:** [S-NEW-1](Semantics.md#s-new-1)
- **Constraints:**
  - The name can't be that of a declaration or a built-in type (**RL2025**), and in `evaluate` it must be new (**RL2029**).
  - The name can be used only after its statement (**RL2014**).
  - A name that is never used is a warning (**RL2028**), since it is probably a misspelling. Changing a named number, text or record doesn't use it. A name in an `evaluate` counts as used.
  - It needs language 0.2.0 (**RL9002**).
- **Valid examples:** `total is price * count`, `greeting is "Hello"`, `evaluate order is Order [price[5]]`
- **Invalid examples:**
  - `Score is 5`, where `Score` is declared (RL2025).
  - `total is 5` and then `total is "five"` (RL2011)
- **Produces:** `IrNaming`; each use of the name is an `IrNamed`
- **Feature:** [L016](../Features/FeatureMap.html#L016)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `named-values`, `named-values-errors`

---

## Values

### G-VAL-1

**Literal values**

- **Syntax:**
  ```ebnf
  literal = STRING | [ "-" ] , NUMBER ;
  ```
- **Meaning:** A value written directly in source. It is a string ([G-LEX-4](#g-lex-4)), of the built-in type `String`, or since 0.2.0 a number ([G-LEX-3](#g-lex-3)), of the built-in type `Num`. `-` makes the number negative. The other form of value, `input`, is [G-VAL-4](#g-val-4).
- **Semantics:** [S-NUM-1](Semantics.md#s-num-1)
- **Constraints:**
  - A value is required where one is expected (**RL1009**).
  - A number needs language 0.2.0 (**RL9002**).
- **Valid examples:** `"Hello World!"`, `7`, `-2.5`
- **Invalid examples:** `evaluate as Console Message.` (no value: RL1009)
- **Produces:** `IrLiteral` of type `String` or `Num`
- **Feature:** [L003](../Features/FeatureMap.html#L003)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `hello-world`, `operation-syntax-errors`, `num-values`

### G-VAL-2

**Treating a value as a context or record (`as`)**

- **Syntax:** `value as name` (see [G-VAL-7](#g-val-7) for what comes first)
- **Meaning:** Treats the value as an instance of the named **context**, or since 0.2.0 a **record**: the instance's primary value (`itself`) is the value, and its other data take their defaults. This happens before the instance is used, e.g. by `evaluate`.
- **Semantics:** [S-AS-1](Semantics.md#s-as-1)
- **Constraints:**
  - The name must match a declared context or record exactly (**RL2008**), and can't be that of an operation (**RL2009**). A record needs language 0.2.0 (**RL9002**), and still can't be evaluated (**RL2012**).
  - The type must have a primary value (**RL2010**) whose type the value suits (**RL2011**): `"…" as Console Message` requires `Console Message` to adapt `String`, e.g. `Console Message :: a String … : context.` Since 0.2.0, a context or record suits it if its own primary value does ([S-DATA-1](Semantics.md#s-data-1)).
  - A name is required after `as` (**RL1010**).
- **Valid examples:** `"Hello World!" as Console Message`, given a context `Console Message :: a String of text to show in the console : context.`, `7 as Points`, given `Points :: Num : record.`, and `score as Points`, given `Score :: Num : context.`
- **Invalid examples:**
  - `"Hello" as Console message`: names match exactly (RL2008).
  - `7 as Console Message`: `as` never converts, so use `to` (RL2011).
  - `"Hello" as Count` where `Count :: Num : context.` (RL2011).
  - `started as Count`, where `started` is an input context without data (RL2011).
- **Produces:** `IrAs` (the value, and the type's symbol id)
- **Feature:** [L003](../Features/FeatureMap.html#L003)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `hello-world`, `operation-errors`, `num-values`, `num-value-errors`

### G-VAL-3

**Contexts evaluated together**

- **Syntax:**
  ```ebnf
  contexts-together = "<" , value , { "," , value } , ">" ;
  ```
- **Meaning:** Groups contexts so that one `evaluate` evaluates them together, for operations that require all of them. The book calls the group an *operable*. It can only follow `evaluate` for now: operables as named values and declared types come later.
- **Semantics:** [S-EVAL-2](Semantics.md#s-eval-2)
- **Constraints:**
  - Every value must be a context (**RL2012**).
  - At least one value is required, and groups don't nest (**RL1009**). The group must be closed (**RL1001**).
- **Valid examples:**
  ```rede
  Greet Visitor :: greets a Visitor with a Console Message : operation <visitor, greeting>?
      evaluate "Greeted a visitor." as Console Message.
  Start :: operation when initialized?
      evaluate <"Welcome!" as Console Message, "Ada" as Visitor>.
  ```
- **Invalid examples:**
  - `evaluate <"Welcome!" as Console Message, "Ada">`: `"Ada"` is a `String`, not a context (RL2012).
  - `evaluate <>` (RL1009)
- **Produces:** `IrOperable`, or just the context when there is only one
- **Feature:** [L007](../Features/FeatureMap.html#L007)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `several-contexts`, `operation-errors`, `operation-syntax-errors`

### G-VAL-4

**Input contexts**

- **Syntax:**
  ```ebnf
  input = name ;
  ```
- **Meaning:** In an operation's logic, the name of one of its parameters ([G-OP-2](#g-op-2)) is the context that the operation was given for it. Its type is the parameter's type. Since 0.2.0, the name may also be a value that the operation has named ([G-IS-2](#g-is-2)) or a type ([G-VAL-5](#g-val-5)). An operation's own names are looked for first.
- **Semantics:** [S-INPUT-1](Semantics.md#s-input-1)
- **Constraints:** The name must match one of the operation's own names or a type exactly (**RL2014**). The name of an operation, or of another operation's parameter, isn't a value. In 0.1.0, neither is a type (**RL9002**).
- **Valid examples:**
  ```rede
  Say Together :: Console Message with Console Message : operation <a, b>?
      evaluate a,
      evaluate b.
  ```
- **Invalid examples:**
  - `operation <message>? evaluate massage.`: no parameter has that name (RL2014).
  - `evaluate Write Console Message.`: an operation can't be evaluated (RL2014).
- **Produces:** `IrInput` (the parameter's name and type), or `IrNamed` for a named value
- **Feature:** [L003](../Features/FeatureMap.html#L003)
- **Since:** 0.1.0
- **Status:** Implemented
- **Conformance:** `input-contexts`, `operation-errors`

### G-VAL-5

**New instances**

- **Syntax:**
  ```ebnf
  instance = name , [ "[" , [ given , { "," , given } ] , "]" ] ;
  given = value | name , "[" , value , "]" ;
  ```
- **Meaning:** The name of a context, record or built-in type makes a new instance of it. Square brackets give some of its data instead of their defaults. A value without a name is the primary value. A built-in type takes no brackets, since its value can be written by itself.
- **Semantics:** [S-NEW-1](Semantics.md#s-new-1)
- **Constraints:**
  - The name must be a declared type or a built-in type (**RL2014**).
  - Each name in the brackets must be data of the type (**RL2017**), and be given once (**RL2026**).
  - The primary value comes first and is given at most once (**RL2027**). The type must have one (**RL2010**).
  - Each value must suit its data (**RL2011**).
  - It needs language 0.2.0 (**RL9002**).
  - If `name[ ]` could be both data of the type and an instance, it is the data.
- **Valid examples:** `Order`, `Order [quantity[3], price[5]]`, `Log Message ["Ready", level[2]]`, `Point [x[1]]`, `Num`
- **Invalid examples:**
  - `Order [weight[3]]`: no such data (RL2017).
  - `Order [5]`, where `Order` has no primary value (RL2010)
- **Produces:** `IrInstance` (its type, and the data given); `IrLiteral` for a built-in type
- **Feature:** [L016](../Features/FeatureMap.html#L016)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `named-values`, `named-values-errors`

### G-VAL-6

**Details**

- **Syntax:**
  ```ebnf
  detailed = basic-value , { detail } ;
  detail = "(" , name , ")" ;
  ```
- **Meaning:** A detail is one of the data inside a context or record, by name. Details can follow each other. The primary value needs none: where a number or text is needed, a context or record stands for its primary value.
- **Semantics:** [S-DATA-1](Semantics.md#s-data-1)
- **Constraints:**
  - The name must be data of the value's type (**RL2017**). The primary value has no name to use here.
  - A parenthesis directly after a name or a detail is always a detail, with or without a space.
  - At most 100 values can be inside each other, counting details (**RL1012**).
- **Valid examples:** `order(price)`, `visitor (first name)`, `segment(start)(x)`
- **Invalid examples:**
  - `segment(middle)`: no such data.
  - `segment()`: a name is needed (RL1010).
- **Produces:** `IrRead` (the value, and the data's name). A primary value that is read is one too, with the name `itself`.
- **Feature:** [L014](../Features/FeatureMap.html#L014)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `reading-data`, `reading-data-errors`

### G-VAL-7

**Arithmetic and the order of parts**

- **Syntax:**
  ```ebnf
  value = product , { ( "+" | "-" ) , product } ; (* since 0.3.0, this is a sum: see G-VAL-10 *)
  product = converted , { ( "*" | "/" | "%" ) , converted } ;
  converted = signed , { ( "as" | "to" ) , name } ;
  signed = [ "-" ] , detailed ;
  basic-value = STRING | NUMBER | name | instance | "itself" | "(" , value , ")" ;
  ```
- **Meaning:** The operators, in the order they apply: `( )` and details, then `-`, then `as` and `to`, then `*`, `/` and `%`, then `+` and `-`. Equal ones apply from left to right. `+` also joins text.
- **Semantics:** [S-NUM-2](Semantics.md#s-num-2), [S-NUM-3](Semantics.md#s-num-3), [S-TEXT-1](Semantics.md#s-text-1)
- **Constraints:**
  - Both sides must be numbers, or for `+` both text (**RL2018**). A context or record stands for its primary value (**RL2010** if it has none).
  - `/` or `%` by a written `0` is an error (**RL2019**). By any other value it is allowed.
  - At most 100 values can be inside each other (**RL1012**).
  - `itself` is allowed only where [G-IS-1](#g-is-1) says.
- **Valid examples:** `score + bonus * 2`, `(1 + 2) as Score`, `-count`, `"Log: " + message`
- **Invalid examples:**
  - `evaluate 1 + 2 as Score`: `as` comes first, so the sum is a `Num` (RL2012).
  - `"Total: " + 5`: use `5 to String` (RL2018).
  - `count / 0` (RL2019)
- **Produces:** `IrOperator` and `IrNegative`, with the type of the left side. Parentheses only decide the structure. `-` directly before a number is part of its `IrLiteral`.
- **Feature:** [L013](../Features/FeatureMap.html#L013)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `arithmetic`, `arithmetic-errors`, `text-with-values`

### G-VAL-8

**Converting**

- **Syntax:**
  ```ebnf
  conversion = signed , "to" , name ;
  ```
- **Meaning:** Turns a number, or since 0.3.0 a `Bool`, into text. The name is `String`, or a context or record whose primary value is a `String`, which gives a new instance of it.
- **Semantics:** [S-TO-1](Semantics.md#s-to-1)
- **Constraints:**
  - The value must be a `Num` or a `Bool`, or a context or record whose primary value is one. No other conversion exists yet (**RL2020**).
  - If nothing needs converting, it is an error (**RL2021**) whose message suggests `as`.
  - The name must be `String` or a declared context or record (**RL2008**, **RL2009**). If declared, it must have a primary value (**RL2010**).
- **Valid examples:** `7 to String`, `score to Console Message`
- **Invalid examples:**
  - `7 to Score`: use `as` (RL2021).
  - `"7" to Score`: text might not be a number (RL2020).
- **Produces:** `IrConvert` (the number or `Bool`), inside an `IrAs` if the name is a context or record
- **Feature:** [L018](../Features/FeatureMap.html#L018)
- **Since:** 0.2.0
- **Status:** Implemented
- **Conformance:** `converting`, `converting-errors`

### G-VAL-9

**Bool values**

- **Syntax:**
  ```ebnf
  literal  = STRING | [ "-" ] , NUMBER | "True" | "False" ;
  stand-in = "[" , ( [ "-" ] , NUMBER | STRING | "True" | "False" ) , "]" ;
  ```
- **Meaning:** `True` and `False` are the two values of the built-in type `Bool`. They can be given wherever a literal can, including as a default.
- **Semantics:** [S-BOOL-1](Semantics.md#s-bool-1)
- **Constraints:**
  - `True` and `False` are keywords, and `Bool` can't be the name of a declaration (**RL2001**).
  - A stand-in for a `Bool` is one of the two (**RL2006**).
  - `to` turns a `Bool` into text, as it does a number ([G-VAL-8](#g-val-8)).
  - They need language 0.3.0 (**RL9002**). In earlier programs and capabilities, the three words are names like any other. A `Bool` that such a capability declares is what the name means in a program that includes it.
- **Valid examples:**
  - `App State :: whether the app runs, as a Bool : context continue running[True].`
  - `app(continue running) is False`
  - `True to Console Message`
- **Invalid examples:**
  - `running[1]`, where `running` is a `Bool` (RL2006)
  - `true`: the words are capitalized (RL2014).
- **Produces:** `IrLiteral` of type `Bool`, and `IrConvert` where it becomes text
- **Feature:** [L022](../Features/FeatureMap.html#L022)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `bool-values`, `bool-values-errors`

### G-VAL-10

**Comparisons and logic**

- **Syntax:**
  ```ebnf
  value  = both , { "||" , both } ;
  both   = test , { "&&" , test } ;
  test   = [ "not" ] , sum , [ comparison , sum | phrase ] ;
  sum    = ? what G-VAL-7 calls value ? ;
  qualification = "when" , ( "initialized" | value ) ;
  ```
- **Meaning:** A comparison is a value, and so is what `not`, `&&` and `||` make of one. Each is a `Bool`. After `when`, any `Bool` can be the condition. The operators apply after arithmetic: `not` and comparisons first, then `&&`, then `||`.
- **Semantics:** [S-BOOL-2](Semantics.md#s-bool-2)
- **Constraints:**
  - Each side of `&&` and `||`, and what follows `not`, must be a `Bool`, or a context or record whose primary value is one (**RL2018**).
  - `=` also compares two `Bool`s. The other comparisons are for numbers (**RL2022**).
  - A comparison compares two values only (**RL1015**). The message suggests `&&`.
  - A condition that isn't a `Bool` is an error (**RL1014**).
  - Inside `< >` after `evaluate`, a comparison needs parentheses.
  - It needs language 0.3.0 (**RL9002**), except for the conditions that [G-OP-4](#g-op-4) had before.
- **Valid examples:**
  - `when app(continue running)`
  - `when count > 0 && count < 5`
  - `large is not count < 100`
  - `when (a = 1 || b = 1) && not done`
- **Invalid examples:**
  - `when count`: a number isn't a condition (RL1014).
  - `when count > 0 && 5`: a number isn't a `Bool` (RL2018).
- **Produces:** `IrComparison`, `IrNot` and `IrLogic`. After `when`, `IrCondition` for a single comparison of numbers or text, and otherwise `IrHolds` (the value).
- **Feature:** [L023](../Features/FeatureMap.html#L023)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `combining-conditions`, `combining-conditions-errors`

---

## Qualifiers

### G-QUAL-2

**Using qualifiers**

- **Syntax:**
  ```ebnf
  qualifier-use = sum , phrase ;
  ```
- **Meaning:** Asks the question of a value, in the same words as the declaration: `number is even`. The result is a `Bool`.
- **Semantics:** [S-QUAL-1](Semantics.md#s-qual-1)
- **Constraints:**
  - The phrase must be one that the type of the value declares, or else the type of its primary value (**RL2045**). The type's own comes first. This goes one level deep, as arithmetic does.
  - Names and phrases are both words, so they are told apart by what is declared: the longest name that is known there, and then a phrase. If more than one reading is possible, it is an error that suggests parentheses (**RL2046**).
  - To compare the answer, it goes in parentheses (**RL1020**): `when (number is even) = ready`.
  - A comma belongs to the phrase if a declared phrase has one there. If what comes before it is a qualifier too, and what comes after it could be the next condition or statement, it is an error that asks for parentheses (**RL1021**). Inside `< >` and `[ ]`, a use whose phrase has commas always needs them.
  - In a statement, `name is …` changes or names a value ([G-IS-1](#g-is-1), [G-IS-2](#g-is-2)). A qualifier is used only where a value belongs.
  - A qualifier is never written in parentheses after the value.
- **Valid examples:**
  - `when number is even`
  - `when not segment(start) is at origin`
  - `ready is order is paid`: names the answer.
- **Invalid examples:**
  - `when number is evn`: no such qualifier. The message suggests a similar one.
  - `when number (is even)`: parentheses are for details ([G-VAL-6](#g-val-6)).
- **Produces:** `IrQualifierUse` (`dataType`, `phrase`, `value`, `arguments`). If the phrase belongs to the type of the primary value, `value` is an `IrRead` of that.
- **Feature:** [L024](../Features/FeatureMap.html#L024)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `qualifiers`, `qualifiers-errors`

### G-QUAL-3

**Giving values to qualifiers**

- **Syntax:**
  ```ebnf
  qualifier-use = sum , phrase-word , { [ "," ] , ( phrase-word | sum ) } ;
  ```
- **Meaning:** Each value takes the place of its type in the phrase: `this matches Num and Num` is used as `position matches 1 and 2`.
- **Semantics:** [S-QUAL-1](Semantics.md#s-qual-1)
- **Constraints:**
  - There must be one value for each type in the phrase, in the same place (**RL2045**), and it must suit the type (**RL2011**). A context or record can stand for its primary value.
  - Arithmetic needs no parentheses. A comparison, `&&`, `||`, or another qualifier with values does.
  - A comma belongs to the phrase if a declared phrase has one there and what follows fits it. Otherwise it separates conditions or statements, as usual. If both readings fit, it is an error that suggests parentheses (**RL1021**).
  - Inside `< >` and `[ ]`, a qualifier whose phrase has commas needs parentheses.
- **Valid examples:**
  - `position matches 1 and 2`
  - `position matches width * 2 and other(y)`
  - `order has at least 10`
  - `when position matches 1, 2, and 3, without Report`: the phrase has two commas, and the third separates the qualifications.
- **Invalid examples:**
  - `position matches 1`: the second value is missing (RL2045).
  - `position matches "a" and 2`: text isn't a `Num` (RL2011).
- **Produces:** the `parameters` of an `IrQualifier`, which its value uses as `IrInput`, and the `arguments` of an `IrQualifierUse`
- **Feature:** [L025](../Features/FeatureMap.html#L025)
- **Since:** 0.3.0
- **Status:** Implemented
- **Conformance:** `qualifiers-with-values`, `qualifiers-with-values-errors`
