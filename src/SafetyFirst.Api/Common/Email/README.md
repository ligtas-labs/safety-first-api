# Safety First emails

Upload each HTML file to Resend and define the listed variables as strings without defaults. Use the verified sender configured in RESEND_FROM_EMAIL. Set the subject in Resend. The API sends the alias and variables. Keep the current account-invitation template if it already uses the hosted image.

| File and suggested alias | Subject | Variables | API environment variable |
|---|---|---|---|
| [account-invitation](Templates/account-invitation.html) | Safety First {{{INVITATION_ROLE}}} invitation | ORGANIZATION_NAME, INVITATION_ROLE, INVITATION_URL | RESEND_INVITATION_TEMPLATE_ID |
| [teacher-join-request](Templates/teacher-join-request.html) | New Teacher access request | ORGANIZATION_NAME, REQUESTS_URL | RESEND_TEACHER_JOIN_REQUEST_TEMPLATE_ID |
| [teacher-request-approved](Templates/teacher-request-approved.html) | Teacher Access Approved \| Safety First | ORGANIZATION_NAME, APP_URL | RESEND_TEACHER_REQUEST_APPROVED_TEMPLATE_ID |
| [teacher-request-declined](Templates/teacher-request-declined.html) | Teacher Access Request Update \| Safety First | ORGANIZATION_NAME | RESEND_TEACHER_REQUEST_DECLINED_TEMPLATE_ID |
| [email-verification-code](Templates/email-verification-code.html) | Verify your email \| Safety First | OTP_CODE | RESEND_EMAIL_VERIFICATION_CODE_TEMPLATE_ID |
| [email-verification](Templates/email-verification.html) | Verify your email \| Safety First | LINK_URL | RESEND_EMAIL_VERIFICATION_TEMPLATE_ID |
| [password-reset-code](Templates/password-reset-code.html) | Reset your password \| Safety First | OTP_CODE | RESEND_PASSWORD_RESET_CODE_TEMPLATE_ID |
| [password-reset](Templates/password-reset.html) | Reset your password \| Safety First | LINK_URL | RESEND_PASSWORD_RESET_TEMPLATE_ID |
| [sign-in-code](Templates/sign-in-code.html) | Sign in to Safety First | OTP_CODE | RESEND_SIGN_IN_CODE_TEMPLATE_ID |
| [magic-link](Templates/magic-link.html) | Sign in to Safety First | LINK_URL | RESEND_MAGIC_LINK_TEMPLATE_ID |

Publish each template, set its ID or alias on the API, and restart. Blank settings use the published alias matching the HTML filename. The HTML files are editable references only. Publish changes in Resend to apply them. A configured template failure does not trigger a second send.

Neon Auth generates and validates codes and links. Enable send.otp and send.magic_link on the development branch only after deploying the signed webhook at /api/auth/email-webhook. Test delivery with your own mailbox before enabling another branch. Keep click tracking disabled for authentication and invitations. The invitation token is in the URL fragment.

Request notifications are best effort after the database save. Invitation failures are recorded and authentication delivery failures return HTTP 503.
