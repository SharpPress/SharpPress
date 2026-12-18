# Hosting SharpPress

A hosting panel can give each customer a finished site, with no setup wizard, by writing one file before the first start.

## How it works

1. Put the SharpPress files in the site folder, as usual.
2. Create the MySQL or MariaDB database and a user for it. SharpPress creates its own tables.
3. Write `pre.config` in the folder SharpPress is started from, which is also where `config.json` lives. Save it as UTF-8 JSON.
4. Start SharpPress. While starting, it:
   1. connects to the database and creates the tables
   2. creates the admin account
   3. saves the site name, description, address, time zone, language and security options
   4. applies the store template, if one is named
5. When setup is done, SharpPress deletes `pre.config`, because it holds passwords. The database details are kept in `config.json`, as after a normal setup.
6. Give the customer the site address and the admin login. They sign in at `/login`.

When a value is missing or wrong:
- SharpPress writes the reason to `logs/latest.log` and keeps `pre.config`.
- Steps that already finished are not repeated or undone.
- Fix the file and restart. The customer can also finish the remaining steps at `/setup`.

If the site is already set up, `pre.config` is ignored and deleted.

## The file

```json
{
  "Language": "en",
  "Database": {
    "Host": "localhost",
    "Port": 3306,
    "Name": "sharppress",
    "User": "sharppress",
    "Password": "database password"
  },
  "Admin": {
    "Username": "owner",
    "Email": "owner@example.com",
    "Password": "Str0ng!pass"
  },
  "Site": {
    "Name": "My Site",
    "Description": "",
    "Url": "https://example.com",
    "Timezone": "UTC",
    "AllowRegistration": false,
    "ForceHttps": true,
    "Template": ""
  },
  "Email": {
    "Host": "smtp.example.com",
    "Port": 587,
    "Username": "mail@example.com",
    "Password": "smtp password",
    "Security": "starttls",
    "From": "",
    "FromName": "My Site"
  }
}
```

The `Email` section is optional. Leave it out and the owner can set up email later in **Settings → Email**.

Property names are not case sensitive. Leave out any optional field to use its default.

### Database without the file

When the `SHARPPRESS_DB_HOST` environment variable is set, the database comes from the environment and the `Database` section can be left out. The other variables are:

| Variable | Default |
|----------|---------|
| `SHARPPRESS_DB_PORT` | `3306` |
| `SHARPPRESS_DB_NAME` | `sharppress` |
| `SHARPPRESS_DB_USER` | `root` |
| `SHARPPRESS_DB_PASSWORD` | empty |

## Fields and the patterns to check them with

Check values with these patterns in the panel before writing the file, and customers never end up with a half set up site. The patterns match exactly what SharpPress accepts. Values are trimmed of spaces at both ends first, except passwords.

| Field | Required | Default | Rule | Pattern |
|-------|----------|---------|------|---------|
| `Language` | no | `en` | A culture code. The admin and setup are translated into `en` and `fa`. Any other valid code is accepted and shown in English. | `^(en\|fa)$` (shipped languages) or `^[A-Za-z0-9-]{1,20}$` (accepted form) |
| `Database.Host` | yes¹ | `localhost` | Host name or IP address, not empty | `^\S+$` |
| `Database.Port` | no | `3306` | Whole number from 1 to 65535 | `^([1-9]\d{0,3}\|[1-5]\d{4}\|6[0-4]\d{3}\|65[0-4]\d{2}\|655[0-2]\d\|6553[0-5])$` |
| `Database.Name` | yes¹ | `sharppress` | Not empty | `^.*\S.*$` |
| `Database.User` | yes¹ | `root` | Not empty | `^.*\S.*$` |
| `Database.Password` | no | empty | Anything | none |
| `Admin.Username` | yes² | | 3 to 48 characters | `^.{3,48}$` |
| `Admin.Email` | yes² | | One `@`, with something on both sides and no line breaks | `^[^@\r\n]+@[^@\r\n]+$` |
| `Admin.Password` | yes² | | 8 to 100 characters, with at least one lower case letter, one upper case letter, one digit and one symbol | `^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^\da-zA-Z]).{8,100}$` |
| `Site.Name` | yes | | 2 to 100 characters | `^.{2,100}$` |
| `Site.Description` | no | empty | At most 300 characters | `^[\s\S]{0,300}$` |
| `Site.Url` | yes | | The site's public address. `https://` is added when no scheme is given, and a trailing `/` is removed. | `^(https?://)?[^\s/]+(/\S*)?$` |
| `Site.Timezone` | no | `UTC` | An IANA time zone name, for example `Europe/Berlin` or `Asia/Tehran`. An unknown name falls back to `UTC`. | `^(UTC\|[A-Za-z_]+(/[A-Za-z0-9_+\-]+){1,2})$` |
| `Site.AllowRegistration` | no | `false` | `true` or `false`, without quotes | JSON boolean |
| `Site.ForceHttps` | no | `false` | `true` or `false`, without quotes. Use `true` when the site is served over HTTPS. | JSON boolean |
| `Site.Template` | no | none | The id of a template in the SharpPress store | `^[a-z0-9][a-z0-9\-]{0,63}$` |
| `Email.Host` | yes³ | | SMTP server host name or IP address, not empty | `^\S+$` |
| `Email.Port` | no | `587` | Whole number from 1 to 65535. Usually `587` for `starttls`, `465` for `ssl` and `25` for `none`. | same as `Database.Port` |
| `Email.Username` | no | empty | SMTP login. Leave empty for a server that needs no login. | none |
| `Email.Password` | no | empty | SMTP password | none |
| `Email.Security` | no | `starttls` | `starttls`, `ssl` or `none`, in any case | `^(?i:starttls\|ssl\|none)$` |
| `Email.From` | yes⁴ | `Email.Username` | The address mail is sent from | `^[^@\s]+@[^@\s]+$` |
| `Email.FromName` | no | empty | The name shown as the sender | none |

¹ Not needed when the database comes from the environment variables.<br>
² Not needed when the database already has an admin account. In that case, that account is kept.<br>
³ Only when the `Email` section is given.<br>
⁴ When `From` is empty, `Username` is used and must then be an email address.

Notes:
- The username and email must not already be used by an account in the database.
- A `Language` that is not a valid culture code is ignored, and the site uses English.
- A template that can't be found or applied doesn't stop the setup. The site is set up without it and the log says why.
- An `Email` section that doesn't pass these rules doesn't stop the setup either. The site is set up without email and the log says which rule failed. The SMTP login is not tried at start, so send a test email from **Settings → Email** to check it.
- The time zone pattern only checks the form of the name. SharpPress also checks the name against the server's time zone list.

## Security

- The file holds the admin and database passwords, so let only the SharpPress process and the panel read it. On Linux, use `chmod 600 pre.config`.
- If SharpPress can't delete the file, it logs this. Delete the file by hand when that happens.
- Use a different admin password for each site, and give it to the customer over a private channel. Ask them to change it after they first sign in.

## Pterodactyl and other game server panels

Write `pre.config` into `/home/container`, the folder the C# egg starts SharpPress from, before the first start. For example, use a file write in the egg's install script, or the panel's file API. The database can come from the panel's database feature. Pass its details either in the `Database` section or through the `SHARPPRESS_DB_*` egg variables.
