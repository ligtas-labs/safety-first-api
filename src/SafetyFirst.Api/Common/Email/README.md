# Safety First emails

Upload each HTML file to Resend and define the listed variables as strings without defaults. Use the verified sender configured in RESEND_FROM_EMAIL. Set the subject in Resend. The API sends the alias and variables. Republish all four organization templates after layout changes.

| File and required alias | Subject | Variables |
|---|---|---|
| [account-invitation](Templates/account-invitation.html) | Safety First {{{INVITATION_ROLE}}} invitation | ORGANIZATION_NAME, INVITATION_ROLE, INVITATION_URL |
| [teacher-join-request](Templates/teacher-join-request.html) | New Teacher access request | ORGANIZATION_NAME, REQUESTS_URL |
| [teacher-request-approved](Templates/teacher-request-approved.html) | Teacher Access Approved \| Safety First | ORGANIZATION_NAME, APP_URL |
| [teacher-request-declined](Templates/teacher-request-declined.html) | Teacher Access Request Update \| Safety First | ORGANIZATION_NAME |
| [email-verification-code](Templates/email-verification-code.html) | Verify your email \| Safety First | OTP_CODE |
| [email-verification](Templates/email-verification.html) | Verify your email \| Safety First | LINK_URL |
| [password-reset-code](Templates/password-reset-code.html) | Reset your password \| Safety First | OTP_CODE |
| [password-reset](Templates/password-reset.html) | Reset your password \| Safety First | LINK_URL |
| [sign-in-code](Templates/sign-in-code.html) | Sign in to Safety First | OTP_CODE |
| [magic-link](Templates/magic-link.html) | Sign in to Safety First | LINK_URL |

Publish each template under the exact alias in [ResendTemplates.cs](ResendTemplates.cs). Check both verification templates separately. The HTML files are editable references only. Publish changes in Resend to apply them. A configured template failure does not trigger a second send.

Neon Auth generates and validates codes and links. Enable send.otp and send.magic_link on the development branch only after deploying the signed webhook at /api/auth/email-webhook. Test delivery with your own mailbox before enabling another branch. Keep click tracking disabled for authentication and invitations. The invitation token is in the URL fragment.

Request notifications are best effort after the database save. Invitation failures are recorded and authentication delivery failures return HTTP 503.
