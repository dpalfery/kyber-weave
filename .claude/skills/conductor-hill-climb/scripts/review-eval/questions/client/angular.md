<!-- files: *.ts, *.html | needs: @angular/core -->
# Angular (untested)

- Does each subscription end with its component (`takeUntilDestroyed`, `async` pipe)? Is one nested in another?
- Is the right operator used: `switchMap` can cancel a save, `mergeMap` can reorder replies? Does one error end a stream that must go on?
- With `OnPush` or signals, does a change in place go unnoticed? Does an effect write a signal it also reads?
- Is a service provided at the level that gives the intended number of instances?
- Does a guard protect only the route while the server allows the call?
- Is `bypassSecurityTrust...` or `innerHTML` used with outside data? Does `@for` track a stable identity?
