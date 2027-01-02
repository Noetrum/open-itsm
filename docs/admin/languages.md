# Languages

The web app comes in English, Spanish, German and French. It follows the language of each person's browser, and is in English when
that's another one. The **Language** list in the account menu, at the top right of every page, chooses one instead. Choosing loads the
app again. The choice is kept in that browser, so it's made once per device.

Dates and numbers follow the language too, and the country of the browser where it names one: Austrian German, for example.

## Notifications and emails

Notifications and emails are written in one language per person, which is kept with the account. It's the app's language the first
time someone opens the app, and changes when they choose another in the **Language** list, on any device. Until someone has opened
the app, theirs are in English. Notifications that were already sent stay as they were.

What people wrote stays as written: notes, titles, and the messages and names of automation rules. Alerts to chat channels are in English.

## What's translated

The translation is being built in parts. So far it covers:

- the portal: help search, the catalog, new requests, and a request with its timeline, files, chat and survey
- notifications, emails, approvals, the navigation and the account menu
- ticket lists, with their filters, advanced search, columns, bulk updates and commands
- tickets, with everything agents see and do on them
- the CMDB: configuration items, impact maps, installed software, licences, contracts, orders and suppliers
- knowledge, with the article editor, releases, the change calendar and the list of chats
- the dashboard, and the reports and dashboards people put together, with their export and import
- the **Process** administration pages: automation, commands, automatic assignment, recurring tickets, service levels, approval policies,
  announcements and the service catalog
- the **Data** administration pages and **Packages**: types with their fields, rules and lifecycles, value lists, list columns and
  configuration packages
- the **System** administration pages: roles and who holds them, people, groups, integrations, webhooks, settings, the audit log and the
  email intake log, with the names of the built-in roles and what each permission allows
- what the server says on these pages when it refuses something, such as why a ticket can't be resolved yet

The CMDB's own administration is still in English: CSV import, identification rules and source precedence, with the refusals met only
there. So is what's wrong with a filter written by hand as JSON Logic. Permissions keep their codes, such as `workitems.read`, and so do
the record types and fields in the audit log. The API itself always answers in English: the web app translates what it
says, so integrations and logs aren't affected. A rule's own message is shown as its author wrote it. What's typed in a search box is the same in every language, such as
`type:incident` or `assignee:me`.

The Spanish, German and French texts haven't been checked by a fluent speaker yet. Corrections are welcome: see
[Improving a translation](../../CONTRIBUTING.md#improving-a-translation).

## Names you can change

Types, statuses, categories, ITIL fields and the fields of configuration items have names that you can change. The ones Noetrum ships with, such as "In progress", are
shown translated on tickets, configuration items and their lists, in the portal and in notifications. Once you rename one, everyone sees the name as you wrote it. Names you add, catalog items, knowledge
articles and announcements are also shown as written, so write them in the language most of your people read.

Your own fields, and the values of your value lists, can have [translations](#translating-your-fields) instead.

The page where you edit a value list has its name and values in the boxes as they're stored, in English for the ones Noetrum ships with.
Changing one there replaces it in every language.

## Translating your fields

The form of a field you added to a type (**Admin → Types**) and the page of a value list (**Admin → Value lists**) have a **Translations** section. Choose a language
and write what its speakers should see: the field's label, help text and options, or the label of each value. The number behind each language says how many texts are done. You need
`metadata.manage`, as for the rest of the form.

- Where a translation is empty, people see Noetrum's own translation if it has one, and otherwise the text as written. You can write your labels in any language and add the others, English included.
- A translation you write replaces the one Noetrum ships with, for example for an incident category.
- Changing a label leaves its translations as they are, so check them too.
- Translations are used throughout the web app: forms, tickets, configuration items, lists and the history of changes. People see a changed one the next time they load the app, or within a few minutes.
- They aren't used in emails and other notifications, report results and CSV files, messages about what's wrong with a value, or the API, which also returns the translations.
- Statuses, service catalog categories and the built-in fields themselves can't be translated here.
- [Packages](configuration.md#moving-configuration-between-environments) carry translations to another environment.
