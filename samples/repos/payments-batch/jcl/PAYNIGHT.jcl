//PAYNIGHT JOB (PAY),'NIGHTLY PAYMENTS',CLASS=A,MSGCLASS=X
//*--------------------------------------------------------------
//* Nightly payment batch
//*--------------------------------------------------------------
//STEP010  EXEC PGM=PAYB010
//CUSTIN   DD DSN=CUST.MASTER.FILE,DISP=SHR
//EXTRACT  DD DSN=PAY.PAYMENT.EXTRACT,DISP=(NEW,CATLG,DELETE)
//STEP020  EXEC PAYPROC
//STEP030  EXEC PGM=IKJEFT01
//SYSTSIN  DD *
  DSN SYSTEM(DB2P)
  RUN PROGRAM(PAYB030) PLAN(PAYPLAN)
  END
/*
