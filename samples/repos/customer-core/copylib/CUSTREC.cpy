000100*----------------------------------------------------------------
000200* CUSTREC - customer record, shared by all applications
000300*----------------------------------------------------------------
000400 01  CUSTOMER-RECORD.
000500     05  CUST-ID               PIC 9(10).
000600     05  CUST-NAME             PIC X(40).
000700     COPY ADDRREC.
